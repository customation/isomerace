using System.Globalization;
using System.Text;

namespace IsomerAce.Data;

/// <summary>
/// Writes the rows of one call as CSV, in UTF-8, to a buffer that is sent on between rows: what
/// <see cref="CsvTarget"/> writes to. It puts the header before the first row, the delimiter between fields,
/// quotes around the texts that need them, and checks that every row has the names of the header. A row whose
/// names come in another order is put in the header's when it ends.
/// </summary>
/// <remarks>
/// The names are given with <see cref="Begin"/> where the source says them before a row is read. Where only
/// a row does, they are those of the first row, and the header is put in front of it when it ends.
/// </remarks>
internal sealed class CsvWriter : IDisposable
{
    /// <summary>How much is held before it is sent on.</summary>
    private const int SendSize = 16 * 1024;

    /// <summary>The most bytes a value that is not text takes: a decimal, a GUID, a date with its offset, a number of 128 bits.</summary>
    private const int ValueSize = 64;

    /// <summary>A text of more characters than this is measured before room is made for it; a shorter one is given the most it can take.</summary>
    private const int MeasuredLength = 1024;

    /// <summary>UTF-8 that throws for half of a surrogate pair, where <see cref="Encoding.UTF8"/> writes another character for it.</summary>
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly CsvFormat _format;
    private readonly byte _delimiter;
    private readonly Utf8Buffer _buffer = Utf8Buffer.Rent();

    private WriteFailure _failure;

    /// <summary>Where the rows go; null where they stay in the buffer.</summary>
    private CsvSink? _sink;

    /// <summary>Whether what is held is sent by <see cref="SendAsync"/>, and so never while a row is written.</summary>
    private bool _awaited;

    /// <summary>The names every row must have, as the source has them.</summary>
    private string[] _names = [];

    /// <summary>The names of the first row while it is written, where they are not known before it; else null.</summary>
    private List<string>? _found;

    /// <summary>The fields the row has so far.</summary>
    private int _field;

    /// <summary>Where the row begins in the buffer.</summary>
    private int _start;

    /// <summary>The fields of a row that are not under their own columns yet; null until a row has names in another order.</summary>
    private CsvRowOrder? _order;

    /// <summary>Whether the row that is written has names in another order than the header.</summary>
    private bool _isOutOfOrder;

    /// <summary>Whether the items of a collection are being written.</summary>
    private bool _inItems;

    public CsvWriter(CsvFormat format)
    {
        _format = format;
        _delimiter = format.Delimiter;
    }

    /// <summary>The rows that are written, the header not counted.</summary>
    public long Rows { get; private set; }

    /// <summary>What is held, as text.</summary>
    public string Text() => _buffer.Text();

    /// <summary>What is held, as a new array.</summary>
    public byte[] ToArray() => _buffer.ToArray();

    // ---- the call ----

    /// <summary>Begins what is written: with the header, where the names are known.</summary>
    /// <param name="names">The names of the rows; null where only the first row says them.</param>
    public void Begin(IReadOnlyList<string>? names)
    {
        if (_format.HasMark)
        {
            "\uFEFF"u8.CopyTo(_buffer.GetSpan(3));
            _buffer.Advance(3);
        }

        if (names is null)
        {
            _found = [];
            return;
        }

        _names = [.. names];
        WriteHeader();
    }

    /// <summary>Says where the rows go, and whether that is awaited.</summary>
    public void SendTo(CsvSink sink, bool awaited)
    {
        _sink = sink;
        _awaited = awaited;
    }

    /// <summary>Sends what is left, and says that it is the last.</summary>
    public void End()
    {
        OpenWithoutRows();
        _sink?.Send(_buffer.Written, Rows, last: true);
    }

    /// <summary>As <see cref="End"/>, without blocking.</summary>
    public ValueTask EndAsync(CancellationToken cancellationToken)
    {
        OpenWithoutRows();
        return _sink?.SendAsync(_buffer.Written, Rows, last: true, cancellationToken) ?? default;
    }

    /// <summary>Between two rows: sends what is held when it has grown to about 16 KB.</summary>
    public ValueTask SendAsync(CancellationToken cancellationToken)
        => _sink is null || _buffer.Count < SendSize ? default : SendHeldAsync(_sink, cancellationToken);

    /// <summary>Throws the failure of the writer, or of where it sends, where <paramref name="error"/> wraps it.</summary>
    public void RethrowIfWrapped(Exception error) => _failure.RethrowIfWrapped(error);

    /// <summary>Gives the buffer back. What it still holds is dropped.</summary>
    public void Dispose() => _buffer.Return();

    // ---- a row ----

    /// <summary>Begins the items that are written; a collection that is one of them has rows of its own, and no row to be.</summary>
    public void BeginItems()
    {
        if (_inItems)
        {
            throw Refused("is itself a collection, and a row holds none. Write the items of the collections one after another, or objects that hold what is to be written");
        }

        _inItems = true;
    }

    public void EndItems() => _inItems = false;

    public void BeginRow()
    {
        _field = 0;
        _start = _buffer.Count;
        _isOutOfOrder = false;
    }

    public void EndRow()
    {
        if (_field == 0)
        {
            throw Refused("holds nothing that can be written as CSV: no value, only objects, collections or nothing at all");
        }

        if (_found is { } found)
        {
            _names = [.. found];
            _found = null;
            PutHeaderBeforeRow();
        }
        else if (_field < _names.Length)
        {
            string missing = _names[_isOutOfOrder ? _order!.FirstEmpty() : _field];
            throw Refused($"has no value for the column '{missing}'. {SameColumns}");
        }
        else if (_isOutOfOrder)
        {
            _order!.Sort(_buffer);
        }

        if (_buffer.Count == _start)
        {
            throw Refused($"is a null in the only column, '{_names[0]}': it would be an empty line, which is passed over when the file is read");
        }

        EndLine();
        Rows++;

        if (Rows == 1 && _sink is not null)
        {
            OpenSink(_sink);
        }

        if (_buffer.Count >= SendSize && !_awaited && _sink is not null)
        {
            SendHeld(_sink);
        }
    }

    /// <summary>A null: an empty field.</summary>
    public void Null(string name) => BeginField(name);

    /// <summary>A text, in quotes where it holds the delimiter, a quote or a line end, or is empty.</summary>
    public void Text(string name, ReadOnlySpan<char> value)
    {
        BeginField(name);
        WriteText(value, name);
    }

    /// <summary>
    /// Begins a field and gives the room for a value that is ASCII and no longer than <see cref="ValueSize"/>;
    /// <see cref="Close"/> ends it.
    /// </summary>
    public Span<byte> Open(string name)
    {
        BeginField(name);
        return _buffer.GetSpan(ValueSize);
    }

    /// <summary>Ends a field that <see cref="Open"/> began, with how many bytes were written.</summary>
    public void Close(int length)
    {
        _buffer.Advance(length);

        if (_format.DelimiterInValues && _buffer.Last(length).IndexOf(_delimiter) >= 0)
        {
            Quote(length);
        }
    }

#if !NETSTANDARD2_0
    /// <summary>A value that formats itself, in the invariant culture, in quotes where its text needs them.</summary>
    public void Formatted<T>(string name, T value) where T : IUtf8SpanFormattable, IFormattable
    {
        BeginField(name);

        if (!value.TryFormat(_buffer.GetSpan(ValueSize), out int length, default, CultureInfo.InvariantCulture))
        {
            // More than there is room for: a type of the caller's can be of any length.
            WriteText(value.ToString(null, CultureInfo.InvariantCulture).AsSpan(), name);
            return;
        }

        _buffer.Advance(length);

        // A type of the caller's writes the bytes itself.
        if (!System.Text.Unicode.Utf8.IsValid(_buffer.Last(length)))
        {
            throw Refused($"has a {typeof(T).Name} in column '{name}' that is written as bytes that are not UTF-8, which cannot be read back");
        }

        QuoteWhereNeeded(length);
    }
#endif

    /// <summary>An item that is null.</summary>
    public void NullRow() => throw Refused("is null. A null item cannot be written as CSV");

    /// <summary>
    /// Begins a row for an item that is a single value, and gives the name its field is written under. The value
    /// is the one column where the options name one column, or where there is no header to have a name in.
    /// </summary>
    public string BeginSingle(Type type)
    {
        string? name = _format.Columns is not { } columns ? _format.HasHeader ? null : "Column1"
            : columns.Length == 1 ? columns[0]
            : throw Refused($"is a single value ({type.Name}), and CsvOptions.Columns has {columns.Length} names. Give one name for it");

        if (name is null)
        {
            throw Refused($"is a single value ({type.Name}), which has no column name. Give its one name in CsvOptions.Columns, or set HasHeader to false");
        }

        BeginRow();
        return name;
    }

    /// <summary>An item that is a single value and has no text.</summary>
    public void NoText(Type type)
        => throw Refused($"is a {type.Name}, which has no text as CSV. Register a conversion of it to text with Mapper.AddConversion");

    private const string SameColumns = "Every row must have the same columns, in any order";

    private void BeginField(string name)
    {
        int index = _field;

        // The names of a compiled method are the same strings for each row: only the first row, and a key that is not kept, compares characters.
        if (_isOutOfOrder || (uint)index >= (uint)_names.Length || !ReferenceEquals(_names[index], name))
        {
            CheckName(index, name);
        }

        _field = index + 1;

        if (index > 0)
        {
            WriteDelimiter();
        }

        if (_isOutOfOrder)
        {
            _order!.Began(_buffer.Count);
        }
    }

    private void CheckName(int index, string name)
    {
        if (_found is not null)
        {
            _found.Add(name);
            return;
        }

        if (!_isOutOfOrder && index < _names.Length && string.Equals(_names[index], name, StringComparison.Ordinal))
        {
            _names[index] = name;
            return;
        }

        if (!_isOutOfOrder)
        {
            _order ??= new CsvRowOrder(_names);
            _order.Begin(index);
            _isOutOfOrder = true;
        }

        if (!_order!.TryPlace(name))
        {
            throw Refused(Array.IndexOf(_names, name) < 0
                ? $"has '{name}', which is none of the columns: {string.Join(", ", _names)}. {SameColumns}"
                : $"has '{name}' more often than there are columns of that name. {SameColumns}");
        }
    }

    private void WriteDelimiter()
    {
        _buffer.GetSpan(1)[0] = _delimiter;
        _buffer.Advance(1);
    }

    private void EndLine()
    {
        "\r\n"u8.CopyTo(_buffer.GetSpan(2));
        _buffer.Advance(2);
    }

    /// <summary>Writes a text, in quotes where it needs them.</summary>
    /// <param name="value">The text.</param>
    /// <param name="column">The column it is in; null for a name in the header.</param>
    private void WriteText(ReadOnlySpan<char> value, string? column)
    {
        // A mark at the very start is taken for the file's own when it is read, unless a quote is before it.
        bool quoted = !value.IsEmpty && value[0] == '\uFEFF' && _buffer.Count == 0 && Rows == 0;

        int length;

        try
        {
            // A character takes three bytes of UTF-8 at most.
            int room = value.Length <= MeasuredLength ? value.Length * 3 : Strict.GetByteCount(value);
            length = Strict.GetBytes(value, _buffer.GetSpan(room));
        }
        catch (EncoderFallbackException error)
        {
            throw NotText(value, column, error);
        }

        _buffer.Advance(length);

        if (quoted)
        {
            Quote(length);
        }
        else
        {
            QuoteWhereNeeded(length);
        }
    }

    /// <summary>Puts the last <paramref name="length"/> bytes, which are a text, in quotes where they hold what must be in them or are none.</summary>
    private void QuoteWhereNeeded(int length)
    {
        if (length == 0 || _buffer.Last(length).IndexOfAny(_format.Stops) >= 0)
        {
            Quote(length);
        }
    }

    /// <summary>Puts the last <paramref name="length"/> bytes in quotes, and doubles each quote in them.</summary>
    private void Quote(int length)
    {
        int quotes = 0;

        foreach (byte value in _buffer.Last(length))
        {
            quotes += value == (byte)'"' ? 1 : 0;
        }

        int more = quotes + 2;
        _buffer.GetSpan(more);
        _buffer.Advance(more);
        Span<byte> field = _buffer.Last(length + more);

        // From the end, so that nothing is written over before it has moved.
        int to = field.Length;
        field[--to] = (byte)'"';

        for (int end = length; quotes > 0; quotes--)
        {
            int quote = field[..end].LastIndexOf((byte)'"');
            int after = end - quote;
            to -= after;
            field[quote..end].CopyTo(field[to..]);
            field[--to] = (byte)'"';
            length = end = quote;
        }

        field[..length].CopyTo(field[1..]);
        field[0] = (byte)'"';
    }

    private void WriteHeader()
    {
        string[] header = _format.Columns ?? _names;

        if (header.Length != _names.Length)
        {
            throw Kept(new InvalidOperationException(
                $"CsvOptions.Columns has {header.Length} names, and the rows have {_names.Length} columns ({string.Join(", ", _names)}). Give one name for each column."));
        }

        // A source without names has no line of them either: its first row is refused.
        if (!_format.HasHeader || header.Length == 0)
        {
            return;
        }

        for (int i = 0; i < header.Length; i++)
        {
            if (i > 0)
            {
                WriteDelimiter();
            }

            WriteText(header[i].AsSpan(), column: null);
        }

        EndLine();
    }

    /// <summary>The first row said the names: the header goes in front of it.</summary>
    private void PutHeaderBeforeRow()
    {
        byte[] row = _buffer.Last(_buffer.Count - _start).ToArray();
        _buffer.Cut(_start);
        WriteHeader();
        _start = _buffer.Count;
        row.CopyTo(_buffer.GetSpan(row.Length));
        _buffer.Advance(row.Length);
    }

    /// <summary>At the end of what has no rows: opens where it goes. What has no header either is nothing, and has no mark.</summary>
    private void OpenWithoutRows()
    {
        if (Rows > 0)
        {
            return;
        }

        // No row said the names, and the options do.
        if (_found is not null && _format.Columns is { } columns)
        {
            _names = columns;
            WriteHeader();
        }

        if (_format.HasMark && _buffer.Count == 3)
        {
            _buffer.Cut(0);
        }

        _sink?.Open(_buffer.Written, Rows);
    }

    private void OpenSink(CsvSink sink)
    {
        try
        {
            sink.Open(_buffer.Written, Rows);
        }
        catch (Exception error)
        {
            _failure.Keep(error);
            throw;
        }
    }

    private void SendHeld(CsvSink sink)
    {
        try
        {
            sink.Send(_buffer.Written, Rows, last: false);
            _buffer.Cut(0);
        }
        catch (Exception error)
        {
            _failure.Keep(error);
            throw;
        }
    }

    private async ValueTask SendHeldAsync(CsvSink sink, CancellationToken cancellationToken)
    {
        await sink.SendAsync(_buffer.Written, Rows, last: false, cancellationToken).ConfigureAwait(false);
        _buffer.Cut(0);
    }

    /// <summary>The error for the row that is written, which is the one after those that are.</summary>
    private InvalidOperationException Refused(string reason) => Kept(new InvalidOperationException($"Row {Rows + 1} {reason}."));

    /// <summary>The error for a text with half of a surrogate pair, which is no character and has no bytes in any encoding.</summary>
    private InvalidOperationException NotText(ReadOnlySpan<char> value, string? column, EncoderFallbackException error)
    {
        int index = 0;

        while (!char.IsSurrogate(value[index]) || (index + 1 < value.Length && char.IsSurrogatePair(value[index], value[index + 1])))
        {
            index += char.IsSurrogate(value[index]) ? 2 : 1;
        }

        string where = column is null ? "The header has a name" : $"Row {Rows + 1} has a text in '{column}'";
        return Kept(new InvalidOperationException(
            $"{where} that is not valid UTF-16: character {index + 1} of it is U+{(int)value[index]:X4}, half of a surrogate pair without the other half.",
            error));
    }

    private InvalidOperationException Kept(InvalidOperationException error)
    {
        _failure.Keep(error);
        return error;
    }
}
