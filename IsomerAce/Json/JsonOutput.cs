using System.Buffers;
using System.Text;

namespace IsomerAce.Json;

/// <summary>
/// A growing buffer a <see cref="System.Text.Json.Utf8JsonWriter"/> writes to,
/// kept for the next call on the same thread so that a call does not allocate a
/// buffer of its own.
/// </summary>
internal sealed class JsonOutput : IBufferWriter<byte>
{
    private const int InitialSize = 4096;

    /// <summary>A buffer that grew beyond this is not kept: one large result must not hold its memory for the life of the thread.</summary>
    private const int KeptSize = 1 << 20;

    [ThreadStatic]
    private static JsonOutput? s_kept;

    private byte[] _buffer = new byte[InitialSize];
    private int _count;

    /// <summary>An empty buffer: the one this thread kept, or a new one. Give it back with <see cref="Return"/>.</summary>
    public static JsonOutput Rent()
    {
        JsonOutput output = s_kept ?? new JsonOutput();

        // Taken out of the slot while in use: a put that writes JSON of its own gets a buffer of its own.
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
