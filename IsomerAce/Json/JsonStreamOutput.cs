using System.Buffers;
using System.Runtime.ExceptionServices;

namespace IsomerAce.Json;

/// <summary>
/// Sends completed buffers to a stream instead of retaining an entire JSON result.
/// Memory is bounded by the buffer size or the largest size hint from the writer
/// (for example, one large string). Disposing abandons pending bytes on failure.
/// </summary>
internal sealed class JsonStreamOutput(Stream stream) : IBufferWriter<byte>, IDisposable
{
    private const int BufferSize = 16 * 1024;
    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
    private int _count;
    private ExceptionDispatchInfo? _failure;

    public void Advance(int count)
    {
        if (count < 0 || count > _buffer.Length - _count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        _count += count;
        if (_count >= BufferSize)
        {
            Send();
        }
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        MakeRoom(sizeHint);
        return _buffer.AsMemory(_count);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        MakeRoom(sizeHint);
        return _buffer.AsSpan(_count);
    }

    private void MakeRoom(int sizeHint)
    {
        if (sizeHint < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeHint));
        }

        int needed = Math.Max(sizeHint, 1);
        if (needed <= _buffer.Length - _count)
        {
            return;
        }

        Send();
        if (needed > _buffer.Length)
        {
            byte[] larger = ArrayPool<byte>.Shared.Rent(needed);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = larger;
        }
    }

    private void Send()
    {
        if (_count != 0)
        {
            try
            {
                stream.Write(_buffer, 0, _count);
                _count = 0;
            }
            catch (Exception error)
            {
                _failure = ExceptionDispatchInfo.Capture(error);
                throw;
            }
        }
    }

    /// <summary>
    /// A source's reporter can wrap an I/O failure as a column/member failure.
    /// Restore that I/O exception, but not an unrelated failure of cleanup.
    /// </summary>
    public void RethrowIfWrapped(Exception error)
    {
        if (_failure == null)
        {
            return;
        }

        for (Exception? inner = error.InnerException; inner != null; inner = inner.InnerException)
        {
            if (ReferenceEquals(inner, _failure.SourceException))
            {
                _failure.Throw();
            }
        }
    }

    public void Flush()
    {
        Send();
        stream.Flush();
    }

    public void Dispose()
    {
        byte[] buffer = _buffer;
        _buffer = [];
        _count = 0;
        if (buffer.Length != 0)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
