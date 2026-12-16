using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
#if !NETSTANDARD2_0
using System.Runtime.Intrinsics;
#endif
using System.Runtime.CompilerServices;

namespace Customation.IsomerAce.Data;

/// <summary>
/// Splits the UTF-8 bytes of a CSV stream into rows and fields, for
/// <see cref="CsvReader"/>. The bytes are read into one pooled buffer, and a
/// row is split where it lies: each field is a start and an end offset in the
/// buffer and a few flags, in arrays that every row reuses. Nothing is
/// allocated per row or per field.
/// </summary>
/// <remarks>
/// <see cref="TakeRow"/> takes one row from the bytes in the buffer, or says
/// that it needs more. It keeps its place, so after <see cref="Fill"/> or
/// <see cref="FillAsync"/> it goes on where it stopped and scans no byte
/// twice, apart from a quote or a carriage return at the end of the data,
/// whose meaning depends on the byte after it. The same method serves the
/// reader's <c>Read</c> and <c>ReadAsync</c>.
/// </remarks>
internal sealed class CsvParser
{
    /// <summary>The flag of a field that was in quotes: empty, it is an empty string, not null.</summary>
    public const byte Quoted = 1;

    /// <summary>The flag of a quoted field with doubled quotes in it, which stand for one quote each.</summary>
    public const byte Doubled = 2;

    private const byte Quote = (byte)'"';
    private const byte CR = (byte)'\r';
    private const byte LF = (byte)'\n';

    /// <summary>The size of the first buffer. A row longer than the buffer doubles it.</summary>
    private const int InitialSize = 128 * 1024;

    /// <summary>What ends an unquoted field when the delimiter is a comma, the usual case.</summary>
    private static readonly SearchValues<byte> CommaStops = SearchValues.Create(",\r\n"u8);

    private static readonly SearchValues<byte> LineEnds = SearchValues.Create("\r\n"u8);

    private readonly Stream _stream;
    private readonly bool _ownsStream;
    private readonly byte _delimiter;

    /// <summary>
    /// The bytes that end an unquoted field: the delimiter and the line ends.
    /// A quote is not among them: it matters only as the first byte of a
    /// field, and that byte is tested on its own.
    /// </summary>
    private readonly SearchValues<byte> _stops;

    private byte[] _buffer;

    /// <summary>The first byte that is still needed: the start of the row being taken.</summary>
    private int _start;

    /// <summary>Where scanning goes on.</summary>
    private int _pos;

    /// <summary>The end of the bytes read so far.</summary>
    private int _end;

    /// <summary>Whether the stream has no more bytes.</summary>
    private bool _eof;

    private State _state = State.Mark;

    /// <summary>The start of the field being scanned; for a quoted field, the byte after the opening quote.</summary>
    private int _fieldBegin;

    /// <summary>Whether the quoted field being scanned has doubled quotes.</summary>
    private bool _doubled;

    /// <summary>The line the quoted field being scanned starts on, for the error when it is not closed.</summary>
    private long _quoteLine;

    /// <summary>The line of the byte at <see cref="_pos"/>.</summary>
    private long _line = 1;

    private int[] _starts = new int[16];
    private int[] _ends = new int[16];
    private byte[] _flags = new byte[16];
    private int _count;

    /// <param name="stream">The stream of UTF-8 bytes.</param>
    /// <param name="ownsStream">Whether disposing the parser disposes the stream.</param>
    /// <param name="delimiter">The byte between fields.</param>
    /// <param name="prefix">Bytes already read from the stream, which come first.</param>
    public CsvParser(Stream stream, bool ownsStream, byte delimiter, ReadOnlySpan<byte> prefix)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        _delimiter = delimiter;
        _stops = delimiter == (byte)',' ? CommaStops : SearchValues.Create([delimiter, CR, LF]);
        _buffer = ArrayPool<byte>.Shared.Rent(InitialSize);
        prefix.CopyTo(_buffer);
        _end = prefix.Length;
    }

    private enum State
    {
        /// <summary>At the start of the stream, where a UTF-8 byte order mark may be.</summary>
        Mark,

        /// <summary>Between rows: empty lines are skipped here.</summary>
        RowStart,

        /// <summary>At the first byte of a field, which says whether it is quoted.</summary>
        FieldStart,

        Unquoted,

        /// <summary>Inside the quotes of a quoted field.</summary>
        Quoted,

        /// <summary>Just after the closing quote of a field.</summary>
        Closed,

        /// <summary>At the line end that ends the row; all its fields are taken.</summary>
        LineEnd,
    }

    /// <summary>What <see cref="TakeRow"/> did.</summary>
    public enum Step
    {
        /// <summary>A row was taken: its fields are in place until the next call.</summary>
        Row,

        /// <summary>The bytes in the buffer end inside a row: fill the buffer and call again.</summary>
        More,

        /// <summary>The stream has no more rows.</summary>
        End,
    }

    /// <summary>The line the row last taken starts on, counted from 1.</summary>
    public long RowLine { get; private set; }

    /// <summary>The number of fields of the row last taken.</summary>
    public int Count => _count;

    /// <summary>The number of fields every row must have; -1 while it is not known.</summary>
    public int Expected { get; set; } = -1;

    /// <summary>The bytes of a field as they are in the file: between the quotes for a quoted one.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ReadOnlySpan<byte> Raw(int index) => _buffer.AsSpan(_starts[index], _ends[index] - _starts[index]);

    /// <summary>The <see cref="Quoted"/> and <see cref="Doubled"/> flags of a field.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte Flags(int index) => _flags[index];

    /// <summary>Whether a field is null: empty and not quoted.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool IsNull(int index) => _flags[index] == 0 && _starts[index] == _ends[index];

    /// <summary>
    /// Takes the next row from the bytes in the buffer. The fields of the row
    /// taken before are lost.
    /// </summary>
    /// <exception cref="FormatException">The row breaks the format; the message names the line.</exception>
    public Step TakeRow()
    {
        if (_state == State.RowStart)
        {
            _count = 0;
        }

        byte[] buffer = _buffer;
        while (true)
        {
            switch (_state)
            {
                case State.Mark:
                    if (_end - _pos < 3 && !_eof)
                    {
                        return Step.More;
                    }

                    if (buffer.AsSpan(_pos, _end - _pos).StartsWith("\uFEFF"u8))
                    {
                        _pos += 3;
                    }

                    _start = _pos;
                    _state = State.RowStart;
                    break;

                case State.RowStart:
                    // The row just taken is done with: from here on only the bytes of the next one are kept.
                    _start = _pos;
                    if (_pos == _end)
                    {
                        return _eof ? Step.End : Step.More;
                    }

                    byte first = buffer[_pos];
                    if (first == LF)
                    {
                        _pos++;
                        _line++;
                        break;
                    }

                    if (first == CR)
                    {
                        if (_pos + 1 == _end && !_eof)
                        {
                            return Step.More;
                        }

                        _pos += _pos + 1 < _end && buffer[_pos + 1] == LF ? 2 : 1;
                        _line++;
                        break;
                    }

                    RowLine = _line;
                    _state = State.FieldStart;
                    goto case State.FieldStart;

                case State.FieldStart:
                {
                    // Most fields are unquoted and lie whole in the buffer: they are taken one after
                    // another with the position in a local, which is stored when the run ends.
                    int pos = _pos;
                    int end = _end;
                    byte delimiter = _delimiter;
                    SearchValues<byte> stops = _stops;

#if !NETSTANDARD2_0
                    if (Vector256.IsHardwareAccelerated)
                    {
                        // 32 bytes at a time: one bit per byte that is a delimiter, a quote or part of a
                        // line end, and then only those bytes are looked at. A row of a hundred bytes
                        // costs four loads, however many fields it has.
                        Vector256<byte> delimiters = Vector256.Create(delimiter);
                        Vector256<byte> quotes = Vector256.Create(Quote);
                        Vector256<byte> feeds = Vector256.Create(LF);
                        Vector256<byte> returns = Vector256.Create(CR);
                        ref byte origin = ref MemoryMarshal.GetArrayDataReference(buffer);

                        // Where the field being scanned starts; pos is how far the scan has come.
                        int field = pos;
                        int count = _count;
                        int[] starts = _starts;
                        int[] ends = _ends;
                        byte[] flags = _flags;

                        while (end - pos >= Vector256<byte>.Count)
                        {
                            Vector256<byte> chunk = Vector256.LoadUnsafe(ref origin, (nuint)pos);
                            uint found = (Vector256.Equals(chunk, delimiters) | Vector256.Equals(chunk, quotes)
                                | Vector256.Equals(chunk, feeds) | Vector256.Equals(chunk, returns)).ExtractMostSignificantBits();

                            for (; found != 0; found &= found - 1)
                            {
                                int at = pos + BitOperations.TrailingZeroCount(found);
                                byte special = buffer[at];

                                if (special == Quote)
                                {
                                    if (at != field)
                                    {
                                        // A quote inside an unquoted field is an ordinary character.
                                        continue;
                                    }

                                    // A quoted field: the code below takes it.
                                    _count = count;
                                    pos = at;
                                    goto OneByOne;
                                }

                                if (count == starts.Length)
                                {
                                    GrowFields();
                                    starts = _starts;
                                    ends = _ends;
                                    flags = _flags;
                                }

                                starts[count] = field;
                                ends[count] = at;
                                flags[count] = 0;
                                count++;

                                if (special != delimiter)
                                {
                                    _count = count;
                                    _pos = at;
                                    _state = State.LineEnd;
                                    goto case State.LineEnd;
                                }

                                field = at + 1;
                            }

                            pos += Vector256<byte>.Count;
                        }

                        _count = count;
                        if (field < pos)
                        {
                            // Fewer than 32 bytes are left and a field is under way: it goes on a byte search.
                            _fieldBegin = field;
                            _pos = pos;
                            _state = State.Unquoted;
                            goto case State.Unquoted;
                        }
                    }

                OneByOne:
#endif
                    while (true)
                    {
                        if (pos == end)
                        {
                            _pos = pos;
                            if (!_eof)
                            {
                                return Step.More;
                            }

                            // The file ends after a delimiter: the last field is empty.
                            Add(pos, pos, 0);
                            return FinishRow();
                        }

                        if (buffer[pos] == Quote)
                        {
                            _pos = pos + 1;
                            break;
                        }

                        int length = buffer.AsSpan(pos, end - pos).IndexOfAny(stops);
                        if (length < 0)
                        {
                            _pos = end;
                            if (!_eof)
                            {
                                _fieldBegin = pos;
                                _state = State.Unquoted;
                                return Step.More;
                            }

                            Add(pos, end, 0);
                            return FinishRow();
                        }

                        Add(pos, pos + length, 0);
                        pos += length;
                        if (buffer[pos] != delimiter)
                        {
                            _pos = pos;
                            _state = State.LineEnd;
                            goto case State.LineEnd;
                        }

                        pos++;
                    }

                    _fieldBegin = _pos;
                    _doubled = false;
                    _quoteLine = _line;
                    _state = State.Quoted;
                    goto case State.Quoted;
                }

                case State.Unquoted:
                    int stop = buffer.AsSpan(_pos, _end - _pos).IndexOfAny(_stops);
                    if (stop < 0)
                    {
                        _pos = _end;
                        if (!_eof)
                        {
                            return Step.More;
                        }

                        Add(_fieldBegin, _end, 0);
                        return FinishRow();
                    }

                    _pos += stop;
                    Add(_fieldBegin, _pos, 0);
                    if (buffer[_pos] == _delimiter)
                    {
                        _pos++;
                        _state = State.FieldStart;
                        goto case State.FieldStart;
                    }

                    _state = State.LineEnd;
                    goto case State.LineEnd;

                case State.Quoted:
                    int quote = buffer.AsSpan(_pos, _end - _pos).IndexOf(Quote);
                    if (quote < 0)
                    {
                        if (_eof)
                        {
                            throw new FormatException(
                                $"The quoted field that starts on line {_quoteLine} is not closed: the file ends inside it. "
                                + "End the field with a double quote, and write each quote inside it twice.");
                        }

                        // A carriage return at the end may be half of a CRLF: it is counted with the next bytes.
                        int scanned = _end;
                        if (scanned > _pos && buffer[scanned - 1] == CR)
                        {
                            scanned--;
                        }

                        _line += CountLineEnds(buffer.AsSpan(_pos, scanned - _pos));
                        _pos = scanned;
                        return Step.More;
                    }

                    _line += CountLineEnds(buffer.AsSpan(_pos, quote));
                    _pos += quote;

                    // Whether the quote closes the field or is the first of two depends on the next byte.
                    if (_pos + 1 == _end && !_eof)
                    {
                        return Step.More;
                    }

                    if (_pos + 1 < _end && buffer[_pos + 1] == Quote)
                    {
                        _doubled = true;
                        _pos += 2;
                        goto case State.Quoted;
                    }

                    Add(_fieldBegin, _pos, (byte)(_doubled ? Quoted | Doubled : Quoted));
                    _pos++;
                    _state = State.Closed;
                    goto case State.Closed;

                case State.Closed:
                    if (_pos == _end)
                    {
                        return _eof ? FinishRow() : Step.More;
                    }

                    byte next = buffer[_pos];
                    if (next == _delimiter)
                    {
                        _pos++;
                        _state = State.FieldStart;
                        goto case State.FieldStart;
                    }

                    if (next == CR || next == LF)
                    {
                        _state = State.LineEnd;
                        goto case State.LineEnd;
                    }

                    throw new FormatException(
                        $"Line {_line}: a quoted field is followed by '{(char)next}' after its closing quote; only the "
                        + "delimiter or a line end may follow it. Write each quote inside a quoted field twice.");

                case State.LineEnd:
                    if (buffer[_pos] == CR)
                    {
                        if (_pos + 1 == _end && !_eof)
                        {
                            return Step.More;
                        }

                        _pos += _pos + 1 < _end && buffer[_pos + 1] == LF ? 2 : 1;
                    }
                    else
                    {
                        _pos++;
                    }

                    _line++;
                    return FinishRow();
            }
        }
    }

    /// <summary>Reads more of the stream into the buffer, after <see cref="TakeRow"/> said <see cref="Step.More"/>.</summary>
    public void Fill()
    {
        MakeRoom();
        int read = _stream.Read(_buffer, _end, _buffer.Length - _end);
        Filled(read);
    }

    /// <summary>As <see cref="Fill"/>, without blocking.</summary>
    public async ValueTask FillAsync(CancellationToken cancellationToken)
    {
        MakeRoom();
        int read = await _stream.ReadAsync(_buffer.AsMemory(_end), cancellationToken).ConfigureAwait(false);
        Filled(read);
    }

    /// <summary>Gives the buffer back to the pool and disposes the stream if the parser owns it. Called once.</summary>
    public void Dispose()
    {
        ReturnBuffer();
        if (_ownsStream)
        {
            _stream.Dispose();
        }
    }

    /// <summary>As <see cref="Dispose"/>, disposing the stream without blocking.</summary>
    public ValueTask DisposeAsync()
    {
        ReturnBuffer();
        return _ownsStream ? _stream.DisposeAsync() : default;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Add(int start, int end, byte flags)
    {
        int index = _count;
        if (index == _starts.Length)
        {
            GrowFields();
        }

        _starts[index] = start;
        _ends[index] = end;
        _flags[index] = flags;
        _count = index + 1;
    }

    private void GrowFields()
    {
        int size = _starts.Length * 2;
        Array.Resize(ref _starts, size);
        Array.Resize(ref _ends, size);
        Array.Resize(ref _flags, size);
    }

    private Step FinishRow()
    {
        _state = State.RowStart;
        if (Expected >= 0 && _count != Expected)
        {
            throw new FormatException(
                $"Line {RowLine} has {_count} fields, expected {Expected}. Every row must have one field per column.");
        }

        return Step.Row;
    }

    private void Filled(int read)
    {
        if (read == 0)
        {
            _eof = true;
        }
        else
        {
            _end += read;
        }
    }

    /// <summary>
    /// Makes room at the end of the buffer for the next read. The bytes before
    /// the row being taken are no longer needed: the row moves to the start.
    /// When the row fills more than half the buffer, it moves to a buffer
    /// twice the size instead. Either way at least a quarter of the buffer is
    /// free for the read, so each byte is moved a bounded number of times.
    /// </summary>
    private void MakeRoom()
    {
        int size = _buffer.Length;
        if (size - _end >= size / 4)
        {
            return;
        }

        int kept = _end - _start;
        byte[] target = _buffer;
        if (kept > size / 2)
        {
            int larger = (int)Math.Min(2L * size, Array.MaxLength);
            if (larger == size)
            {
                throw new FormatException(
                    $"The row that starts on line {RowLine} is longer than {size} bytes, which is more than one buffer can hold.");
            }

            target = ArrayPool<byte>.Shared.Rent(larger);
        }

        _buffer.AsSpan(_start, kept).CopyTo(target);
        if (target != _buffer)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = target;
        }

        int shift = _start;
        _start = 0;
        _end -= shift;
        _pos -= shift;
        _fieldBegin -= shift;
        for (int i = 0; i < _count; i++)
        {
            _starts[i] -= shift;
            _ends[i] -= shift;
        }
    }

    private void ReturnBuffer()
    {
        byte[] buffer = _buffer;
        if (buffer.Length > 0)
        {
            _buffer = [];
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>The line ends in the bytes of a quoted field: LF, CRLF or a lone CR. A CR at the end counts as a lone one.</summary>
    private static int CountLineEnds(ReadOnlySpan<byte> bytes)
    {
        int count = 0;
        int found;
        while ((found = bytes.IndexOfAny(LineEnds)) >= 0)
        {
            count++;
            if (bytes[found] == CR && found + 1 < bytes.Length && bytes[found + 1] == LF)
            {
                found++;
            }

            bytes = bytes[(found + 1)..];
        }

        return count;
    }
}
