using System.Buffers;
using System.Text;

namespace IsomerAce;

/// <summary>
/// A growing buffer of UTF-8 that an output writes to, kept for the next call on
/// the same thread so that a call does not allocate a buffer of its own.
/// </summary>
internal sealed class Utf8Buffer : IBufferWriter<byte>
{
    private const int InitialSize = 4096;

    /// <summary>A buffer that grew beyond this is not kept: one large result must not hold its memory for the life of the thread.</summary>
    private const int KeptSize = 1 << 20;

    [ThreadStatic]
    private static Utf8Buffer? s_kept;

    private byte[] _buffer = new byte[InitialSize];
    private int _count;

    /// <summary>An empty buffer: the one this thread kept, or a new one. Give it back with <see cref="Return"/>.</summary>
    public static Utf8Buffer Rent()
    {
        Utf8Buffer output = s_kept ?? new Utf8Buffer();

        // Taken out of the slot while in use: a put that writes something of its own gets a buffer of its own.
        s_kept = null;
        output._count = 0;
        return output;
    }

    /// <summary>Keeps the buffer for the next call on this thread, unless it has grown large.</summary>
    public void Return()
    {
        if (_buffer.Length <= KeptSize)
        {
            s_kept = this;
        }
    }

    /// <summary>How many bytes have been written.</summary>
    public int Count => _count;

    /// <summary>What has been written, where it lies: valid until the next write.</summary>
    public ArraySegment<byte> Written => new(_buffer, 0, _count);

    /// <summary>The last <paramref name="count"/> bytes written, to change where they lie: valid until the next write.</summary>
    public Span<byte> Last(int count) => _buffer.AsSpan(_count - count, count);

    /// <summary>Forgets what was written after the first <paramref name="count"/> bytes.</summary>
    public void Cut(int count) => _count = count;

    /// <summary>What has been written, as text.</summary>
    public string Text() => Encoding.UTF8.GetString(_buffer, 0, _count);

    /// <summary>What has been written, as a new array.</summary>
    public byte[] ToArray()
    {
        byte[] result = new byte[_count];
        Buffer.BlockCopy(_buffer, 0, result, 0, _count);
        return result;
    }

    public void Advance(int count)
    {
        if (count < 0 || count > _buffer.Length - _count)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        _count += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        Grow(sizeHint);
        return _buffer.AsMemory(_count);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        Grow(sizeHint);
        return _buffer.AsSpan(_count);
    }

    private void Grow(int sizeHint)
    {
        if (sizeHint < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeHint));
        }

        int needed = Math.Max(sizeHint, 1);

        if (_buffer.Length - _count < needed)
        {
            Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _count + needed));
        }
    }
}
