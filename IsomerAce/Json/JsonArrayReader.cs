using System.Buffers;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// Takes the elements of a top-level JSON array out of the blocks a stream
/// gives, one document or one reader for each element, as soon as the element is whole in
/// the buffer. Nothing but the bytes not yet used are kept, so a file of any
/// length needs the memory of its largest element.
/// </summary>
/// <remarks>
/// The reader is a ref struct and cannot live across an await, so this class
/// holds what carries over from one block to the next (the unused bytes and the
/// reader's state) and does the parsing of what a block holds in
/// <see cref="Next()"/>, which is synchronous. What it needs to be filled from
/// is asked for by <see cref="Next()"/> returning <see cref="Step.NeedMore"/>;
/// the caller reads the stream into <see cref="Room"/> and says how much came
/// with <see cref="Filled"/>, so that the same code serves the blocking and
/// the asynchronous read.
/// </remarks>
internal sealed class JsonArrayReader : IDisposable
{
    private const int FirstSize = 16 * 1024;

    private byte[] _buffer = ArrayPool<byte>.Shared.Rent(FirstSize);
    private int _start;
    private int _end;
    private bool _final;
    private bool _started;
    private bool _opened;
    private bool _closed;
    private JsonReaderState _state;

    // Where the element is that Next() found, in the buffer.
    private int _elementAt;
    private int _elementLength;

    // An object or array that is not whole yet is scanned for its closing bracket as the bytes come, so that it is parsed once, when it can be whole.
    private bool _scanning;
    private bool _scanDone;
    private int _scanned;
    private int _depth;
    private bool _inString;
    private bool _escaped;

    /// <summary>What <see cref="Next()"/> found.</summary>
    internal enum Step
    {
        /// <summary>An element, in the document given.</summary>
        Element,

        /// <summary>The buffer holds no more whole elements: read more of the stream.</summary>
        NeedMore,

        /// <summary>The array is closed and nothing but white space follows.</summary>
        End,
    }

    /// <summary>The part of the buffer to read the next block into: made room in when the bytes in it are used up or it is full.</summary>
    public Memory<byte> Room()
    {
        if (_start == _end)
        {
            _start = _end = 0;
        }
        else if (_end == _buffer.Length)
        {
            if (_start > 0)
            {
                Compact();
            }
            else
            {
                Grow();
            }
        }
        else if (_start > 0 && _buffer.Length - _end < _buffer.Length / 4)
        {
            Compact();
        }

        return _buffer.AsMemory(_end);
    }

    /// <summary>Says that <paramref name="count"/> bytes were read into <see cref="Room"/>; none means the stream has ended.</summary>
    public void Filled(int count)
    {
        if (count == 0)
        {
            _final = true;
        }
        else
        {
            _end += count;
        }
    }

    /// <summary>
    /// Takes the next element of the array out of the bytes held.
    /// </summary>
    /// <param name="document">The element, to be disposed by the caller; null unless the step is <see cref="Step.Element"/>.</param>
    /// <exception cref="InvalidOperationException">The document is not an array.</exception>
    /// <exception cref="JsonException">The document is not JSON, or has content after the array.</exception>
    public Step Next(out JsonDocument? document) => Advance(parse: true, out document);

    /// <summary>
    /// Takes the next element of the array out of the bytes held, as bytes: they are where
    /// <see cref="Element"/> reads them, until the next call of this.
    /// </summary>
    /// <exception cref="InvalidOperationException">The document is not an array.</exception>
    /// <exception cref="JsonException">The document is not JSON, or has content after the array.</exception>
    public Step Next() => Advance(parse: false, out _);

    /// <summary>
    /// A reader over the element <see cref="Next()"/> found, on its first token: the element is whole and the
    /// reader ends with it, so a read of it needs no more bytes.
    /// </summary>
    public Utf8JsonReader Element()
    {
        Utf8JsonReader reader = new(new ReadOnlySpan<byte>(_buffer, _elementAt, _elementLength), isFinalBlock: true, state: default);
        reader.Read();
        return reader;
    }

    /// <summary>The bytes of the element <see cref="Next()"/> found, where they are until the next call of this.</summary>
    public ReadOnlyMemory<byte> Held() => new(_buffer, _elementAt, _elementLength);

    private Step Advance(bool parse, out JsonDocument? document)
    {
        document = null;

        if (!_started)
        {
            // A byte order mark is skipped, once there are bytes enough to tell.
            if (_end - _start < 3 && !_final)
            {
                return Step.NeedMore;
            }

            if (_end - _start >= 3 && _buffer[_start] == 0xEF && _buffer[_start + 1] == 0xBB && _buffer[_start + 2] == 0xBF)
            {
                _start += 3;
            }

            _started = true;
        }

        Utf8JsonReader reader = Start();

        if (!_opened)
        {
            if (!reader.Read())
            {
                Keep(ref reader);
                return More();
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new InvalidOperationException(
                    $"MapAll and Stream read the elements of a JSON array, and the document starts with a JSON {Kind(reader.TokenType)}. Use Map for a single value.");
            }

            _opened = true;
            Keep(ref reader);
            reader = Start();
        }

        if (_closed)
        {
            return Rest(ref reader);
        }

        // An element that went on past the bytes held is not parsed again until its closing bracket has come.
        if (_scanning && !_final && !_scanDone && !Scan())
        {
            return Step.NeedMore;
        }

        Utf8JsonReader before = reader;

        if (!reader.Read())
        {
            Keep(ref reader);
            return More();
        }

        if (reader.TokenType == JsonTokenType.EndArray)
        {
            _closed = true;
            Keep(ref reader);
            reader = Start();
            return Rest(ref reader);
        }

        int first = (int)reader.TokenStartIndex;

        if (!(parse ? JsonDocument.TryParseValue(ref reader, out document) : reader.TrySkip()))
        {
            // The element goes on in the next block, and the reader cannot be taken up in the middle of one.
            // The element is parsed again from its first byte, but only once it can be whole.
            if (!_final)
            {
                if (_scanning)
                {
                    _scanning = false;
                }
                else
                {
                    BeginScan(first);
                    Scan();
                }
            }

            Keep(ref before);
            return More();
        }

        _scanning = false;

        if (!parse)
        {
            _elementAt = _start + first;
            _elementLength = (int)reader.BytesConsumed - first;
        }

        Keep(ref reader);
        return Step.Element;
    }

    public void Dispose()
    {
        if (_buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = [];
        }
    }

    /// <summary>Starts the scan of an element whose first byte is <paramref name="first"/> bytes after the first byte held.</summary>
    private void BeginScan(int first)
    {
        _scanning = true;
        _scanDone = false;
        _scanned = first + 1;
        _depth = 1;
        _inString = false;
        _escaped = false;
    }

    /// <summary>
    /// Goes on through the bytes held that were not scanned, tracking how deep in objects and arrays it is and
    /// whether it is inside a string. The bytes of a character longer than one byte are never a quote or a backslash.
    /// </summary>
    /// <returns>Whether the bracket that closes the element has been found.</returns>
    private bool Scan()
    {
        if (_scanDone)
        {
            return true;
        }

        int held = _end - _start;

        for (; _scanned < held; _scanned++)
        {
            byte current = _buffer[_start + _scanned];

            if (_inString)
            {
                if (_escaped)
                {
                    _escaped = false;
                }
                else if (current == (byte)'\\')
                {
                    _escaped = true;
                }
                else if (current == (byte)'"')
                {
                    _inString = false;
                }
            }
            else if (current == (byte)'"')
            {
                _inString = true;
            }
            else if (current is (byte)'{' or (byte)'[')
            {
                _depth++;
            }
            else if (current is (byte)'}' or (byte)']')
            {
                _depth--;

                if (_depth == 0)
                {
                    _scanned++;
                    _scanDone = true;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>After the array: only white space may follow, to the end of the stream.</summary>
    private Step Rest(ref Utf8JsonReader reader)
    {
        if (reader.Read())
        {
            throw new JsonException("The JSON array is followed by more content. After its closing bracket only white space may follow.");
        }

        Keep(ref reader);
        return _final ? Step.End : Step.NeedMore;
    }

    /// <summary>More is wanted: it is an error when the stream has ended already, which the reader would have thrown for.</summary>
    private Step More()
        => _final ? throw new JsonException("The JSON ends before the array is closed.") : Step.NeedMore;

    private Utf8JsonReader Start() => new(new ReadOnlySpan<byte>(_buffer, _start, _end - _start), _final, _state);

    /// <summary>Takes what the reader has used as used, and its state as the one to go on from.</summary>
    private void Keep(ref Utf8JsonReader reader)
    {
        _start += (int)reader.BytesConsumed;
        _state = reader.CurrentState;
    }

    private void Compact()
    {
        Buffer.BlockCopy(_buffer, _start, _buffer, 0, _end - _start);
        _end -= _start;
        _start = 0;
    }

    /// <summary>A buffer twice as long, for an element that does not fit.</summary>
    private void Grow()
    {
        byte[] larger = ArrayPool<byte>.Shared.Rent(_buffer.Length * 2);
        Buffer.BlockCopy(_buffer, 0, larger, 0, _end);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = larger;
    }

    private static string Kind(JsonTokenType type) => type switch
    {
        JsonTokenType.StartObject => "object",
        JsonTokenType.String => "string",
        JsonTokenType.Number => "number",
        JsonTokenType.True or JsonTokenType.False => "boolean",
        JsonTokenType.Null => "null",
        _ => type.ToString(),
    };
}
