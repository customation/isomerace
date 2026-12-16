#if NETSTANDARD2_0
using System.Text;

namespace Customation.IsomerAce;

/// <summary>
/// A read-only stream that reads another stream as one encoding and hands out
/// its text as another. The bytes of the inner stream go through a decoder, and
/// the characters through an encoder, so a character split between two reads
/// is kept until the rest arrives. Bytes the decoder cannot read, and
/// characters the encoder cannot write, are handled as the encodings'
/// fallbacks say.
/// </summary>
internal sealed class TranscodingStream : Stream
{
    private const int ReadSize = 4096;

    private readonly Stream _inner;
    private readonly bool _leaveOpen;
    private readonly Decoder _decoder;
    private readonly Encoder _encoder;
    private readonly byte[] _raw = new byte[ReadSize];
    private readonly char[] _chars;
    private readonly byte[] _encoded;

    private int _encodedStart;
    private int _encodedEnd;
    private bool _ended;
    private bool _disposed;

    public TranscodingStream(Stream inner, Encoding innerEncoding, Encoding outerEncoding, bool leaveOpen)
    {
        _inner = inner;
        _leaveOpen = leaveOpen;
        _decoder = innerEncoding.GetDecoder();
        _encoder = outerEncoding.GetEncoder();
        _chars = new char[innerEncoding.GetMaxCharCount(ReadSize)];
        _encoded = new byte[outerEncoding.GetMaxByteCount(_chars.Length)];
    }

    public override bool CanRead => !_disposed;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        Check(buffer, offset, count);
        while (true)
        {
            int copied = Copy(buffer, offset, count);
            if (copied > 0 || count == 0 || _ended)
            {
                return copied;
            }

            Transcode(_inner.Read(_raw, 0, _raw.Length));
        }
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        Check(buffer, offset, count);
        while (true)
        {
            int copied = Copy(buffer, offset, count);
            if (copied > 0 || count == 0 || _ended)
            {
                return copied;
            }

            Transcode(await _inner.ReadAsync(_raw, 0, _raw.Length, cancellationToken).ConfigureAwait(false));
        }
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            if (!_leaveOpen)
            {
                _inner.Dispose();
            }
        }

        base.Dispose(disposing);
    }

    private void Check(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (offset < 0 || count < 0 || buffer.Length - offset < count)
        {
            throw new ArgumentOutOfRangeException(offset < 0 ? nameof(offset) : nameof(count));
        }

        if (_disposed)
        {
            throw new ObjectDisposedException(GetType().Name);
        }
    }

    /// <summary>Hands out what is already encoded.</summary>
    private int Copy(byte[] buffer, int offset, int count)
    {
        int length = Math.Min(count, _encodedEnd - _encodedStart);
        Buffer.BlockCopy(_encoded, _encodedStart, buffer, offset, length);
        _encodedStart += length;
        return length;
    }

    /// <summary>Takes the bytes just read from the inner stream through the decoder and encoder; none left means the stream has ended.</summary>
    private void Transcode(int read)
    {
        bool flush = read == 0;
        int chars = _decoder.GetChars(_raw, 0, read, _chars, 0, flush);
        _encodedStart = 0;
        _encodedEnd = _encoder.GetBytes(_chars, 0, chars, _encoded, 0, flush);
        _ended = flush;
    }
}
#endif
