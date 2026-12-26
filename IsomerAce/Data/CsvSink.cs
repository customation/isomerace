using System.Buffers;
using System.Text;

namespace IsomerAce.Data;

/// <summary>Where the rows a <see cref="CsvWriter"/> has finished go, a stretch at a time.</summary>
internal abstract class CsvSink
{
    /// <summary>Called once before the first send: when the first row is whole, or at the end where there is none.</summary>
    /// <param name="utf8">What is held so far: the header, and the first row where there is one. It is not sent by this.</param>
    /// <param name="rows">How many rows are in it.</param>
    public virtual void Open(ArraySegment<byte> utf8, long rows)
    {
    }

    /// <summary>Sends <paramref name="utf8"/>, whole rows, on.</summary>
    /// <param name="utf8">What is sent; it is used again when the call returns.</param>
    /// <param name="rows">The number of the last row in it, which is how many are written.</param>
    /// <param name="last">Whether nothing comes after it.</param>
    public abstract void Send(ArraySegment<byte> utf8, long rows, bool last);

    /// <summary>As <see cref="Send"/>, without blocking.</summary>
    public abstract ValueTask SendAsync(ArraySegment<byte> utf8, long rows, bool last, CancellationToken cancellationToken);
}

/// <summary>Rows that go to a buffer writer of the caller's, which takes memory and never blocks.</summary>
internal sealed class CsvBufferSink(IBufferWriter<byte> target) : CsvSink
{
    public override void Send(ArraySegment<byte> utf8, long rows, bool last) => target.Write(utf8.AsSpan());

    public override ValueTask SendAsync(ArraySegment<byte> utf8, long rows, bool last, CancellationToken cancellationToken)
    {
        Send(utf8, rows, last);
        return default;
    }
}

/// <summary>Rows that go to a stream, in the encoding of the format; the last of them flush it.</summary>
internal sealed class CsvStreamSink(Stream target, CsvFormat format) : CsvSink
{
    private readonly CsvEncoder? _encoder = format.Encoding is { } encoding ? new CsvEncoder(encoding) : null;

    public override void Send(ArraySegment<byte> utf8, long rows, bool last)
    {
        ArraySegment<byte> bytes = Encoded(utf8, rows, last);

        if (bytes.Count > 0)
        {
            target.Write(bytes.Array!, bytes.Offset, bytes.Count);
        }

        if (last)
        {
            target.Flush();
        }
    }

    public override async ValueTask SendAsync(ArraySegment<byte> utf8, long rows, bool last, CancellationToken cancellationToken)
    {
        ArraySegment<byte> bytes = Encoded(utf8, rows, last);

        if (bytes.Count > 0)
        {
            await target.WriteAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        if (last)
        {
            await target.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private ArraySegment<byte> Encoded(ArraySegment<byte> utf8, long rows, bool last) => _encoder is null ? utf8 : _encoder.Encode(utf8, rows, last);
}

/// <summary>
/// Rows that go to a file of their own, made or emptied when the first of them is whole and the encoding has its
/// characters: a write that fails before that leaves the file that is there.
/// </summary>
internal sealed class CsvFileSink(string path, FileOptions options, CsvFormat format) : CsvSink
{
    private FileStream? _file;
    private CsvStreamSink? _rows;

    /// <summary>Opens the file for this call alone. FileStream's own buffer is turned off (a size of 1): the writer has its own.</summary>
    public override void Open(ArraySegment<byte> utf8, long rows)
    {
        // Encoded for the characters the encoding does not have alone, by an encoder that is not the one the rows go through.
        if (format.Encoding is { } encoding)
        {
            new CsvEncoder(encoding).Encode(utf8, rows, last: true);
        }

        _file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 1, options);
        _rows = new CsvStreamSink(_file, format);
    }

    public override void Send(ArraySegment<byte> utf8, long rows, bool last) => _rows!.Send(utf8, rows, last);

    public override ValueTask SendAsync(ArraySegment<byte> utf8, long rows, bool last, CancellationToken cancellationToken)
        => _rows!.SendAsync(utf8, rows, last, cancellationToken);

    /// <summary>Closes the file, where it was opened.</summary>
    public void Close() => _file?.Dispose();

    /// <summary>As <see cref="Close"/>, without blocking.</summary>
    public ValueTask CloseAsync() => _file?.DisposeAsync() ?? default;

    /// <summary>
    /// Deletes what a failed write left, where the file was opened. The failure of the write is the one to
    /// throw, not one of this.
    /// </summary>
    public void Delete()
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            File.Delete(_file.Name);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// UTF-8 as another encoding, a stretch at a time. A stretch holds whole characters; what the encoding
/// carries from one to the next is kept between them. The arrays are used again for each stretch.
/// </summary>
internal sealed class CsvEncoder(Encoding encoding)
{
    private readonly Encoder _encoder = encoding.GetEncoder();
    private char[] _characters = [];
    private byte[] _bytes = [];

    /// <summary>The characters of <paramref name="utf8"/> in the encoding, valid until the next call.</summary>
    /// <param name="utf8">Whole rows.</param>
    /// <param name="rows">The number of the last of them.</param>
    /// <param name="last">Whether nothing comes after them.</param>
    /// <exception cref="InvalidOperationException">The encoding does not have a character; the message names its row.</exception>
    public ArraySegment<byte> Encode(ArraySegment<byte> utf8, long rows, bool last)
    {
        // A character takes a byte of UTF-8 at least. Half as much again leaves room for the next stretch, which is about as long.
        if (_characters.Length < utf8.Count)
        {
            _characters = new char[utf8.Count + (utf8.Count / 2)];
        }

        int characters = Encoding.UTF8.GetChars(utf8.Array!, utf8.Offset, utf8.Count, _characters, 0);
        int bytes;

        try
        {
            bytes = _encoder.GetByteCount(_characters, 0, characters, last);
        }
        catch (EncoderFallbackException error)
        {
            throw Missing(error, _characters.AsSpan(0, characters), rows);
        }

        if (_bytes.Length < bytes)
        {
            _bytes = new byte[bytes + (bytes / 2)];
        }

        return new ArraySegment<byte>(_bytes, 0, _encoder.GetBytes(_characters, 0, characters, _bytes, 0, last));
    }

    /// <summary>The error for a character the encoding does not have, with the row it is in.</summary>
    private InvalidOperationException Missing(EncoderFallbackException error, ReadOnlySpan<char> characters, long rows)
    {
        bool pair = error.CharUnknownHigh != '\0';
        string character = pair ? new string([error.CharUnknownHigh, error.CharUnknownLow]) : error.CharUnknown.ToString();

        // The encoding stops at the first character it does not have, so the first place that has this one is where.
        ReadOnlySpan<char> after = characters[characters.IndexOf(character.AsSpan())..];

        // The lines that end from there on are its own row and those after it. A line end in a field is in quotes, and
        // seen from the end of the text, where no quote is open, those are the ones after an odd number of quotes.
        bool quoted = false;

        for (int i = after.Length - 1; i >= 0; i--)
        {
            quoted ^= after[i] == '"';
            rows -= after[i] == '\n' && !quoted ? 1 : 0;
        }

        string where = rows < 0 ? "The header" : $"Row {rows + 1}";
        int code = pair ? char.ConvertToUtf32(error.CharUnknownHigh, error.CharUnknownLow) : error.CharUnknown;
        return new InvalidOperationException(
            $"{where} has '{character}' (U+{code:X4}), which CsvOptions.Encoding, {encoding.WebName}, does not have. Write it as UTF-8, or without the character.",
            error);
    }
}
