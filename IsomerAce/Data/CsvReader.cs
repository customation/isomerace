using System.Buffers;
using System.Collections;
using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;

namespace IsomerAce.Data;

/// <summary>
/// Reads the rows of a CSV file, forward only, as a <see cref="DbDataReader"/>:
/// so a file can be mapped as a query result is, or copied into a table.
/// Open one with <see cref="CsvInput.Open"/>; the format is
/// described at <see cref="Csv"/>.
/// </summary>
/// <remarks>
/// <para>
/// The header is read when the reader is opened, so <see cref="FieldCount"/>
/// and <see cref="GetName"/> work before the first <see cref="Read"/>, as with
/// a database reader.
/// </para>
/// <para>
/// Every column is text: <see cref="GetFieldType"/> is <see cref="string"/>.
/// The typed getters (<see cref="GetInt32"/>, <see cref="GetDateTime"/> and
/// the others) parse the field as that type, with the invariant culture,
/// straight from the bytes of the file. Spaces and tabs around the value are
/// ignored by them, not by <see cref="GetString"/>. A typed getter on a null
/// field throws <see cref="InvalidCastException"/>: test
/// <see cref="IsDBNull"/> first. A field that does not parse throws
/// <see cref="FormatException"/> naming the line and the column. So does text
/// that is not valid UTF-8, whichever getter reads it.
/// </para>
/// <para>
/// The values of a row are valid until the next <see cref="Read"/>.
/// The reader allocates nothing per row or per field beyond the strings that
/// <see cref="GetString"/> and <see cref="GetValue"/> return.
/// </para>
/// </remarks>
#if NETSTANDARD2_0
public sealed class CsvReader : DbDataReader, IAsyncDisposable
#else
public sealed class CsvReader : DbDataReader
#endif
{
    /// <summary>The longest field, in bytes, that a date, time or GUID is parsed from without allocating.</summary>
    private const int CharScratch = 64;

    private const byte Quote = (byte)'"';

    private static readonly CsvOptions Defaults = new();

    private static readonly Task<bool> True = Task.FromResult(true);

    private static readonly Task<bool> False = Task.FromResult(false);

    /// <summary>Decodes field text; bytes that are not UTF-8 are an error, not a replacement character.</summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly CsvParser _parser;

    /// <summary>The column names; empty until the header has been dealt with.</summary>
    private string[] _names = [];

    /// <summary>For the contents of quoted fields with doubled quotes, with one quote of each pair; rented when first needed.</summary>
    private byte[] _scratch = [];

    /// <summary>The fields of the current row: the column count while on a row, 0 before the first and after the last.</summary>
    private int _fields;

    /// <summary>The rows handed out so far.</summary>
    private long _rows;

    /// <summary>Whether the parser holds a row that has not been handed out yet: taken to learn the columns, or by <see cref="HasRows"/>.</summary>
    private bool _peeked;

    /// <summary>Whether the parser has said there are no more rows.</summary>
    private bool _ended;

    private bool _closed;

    /// <summary>Opens a reader on a stream and reads the header.</summary>
    /// <exception cref="ArgumentException">The options are not valid.</exception>
    /// <exception cref="FormatException">The first rows break the format.</exception>
    internal CsvReader(Stream stream, CsvOptions? options, bool leaveOpen)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= Defaults;

        CsvParser? parser = null;
        try
        {
            (byte delimiter, IReadOnlyList<string>? columns) = Check(options);
            Span<byte> mark = stackalloc byte[2];
            int length = options.Encoding is null ? stream.ReadAtLeast(mark, mark.Length, throwOnEndOfStream: false) : 0;
            parser = Open(stream, options.Encoding, leaveOpen, delimiter, mark[..length]);
            _parser = parser;

            bool row = BeginHeader(options, columns) && TakeRow();
            EndHeader(options, columns, row);
        }
        catch
        {
            // Gives back the scratch buffer a header name may have rented.
            Closing();

            if (parser is not null)
            {
                parser.Dispose();
            }
            else if (!leaveOpen)
            {
                stream.Dispose();
            }

            throw;
        }
    }

    private CsvReader(CsvParser parser) => _parser = parser;

    /// <summary>
    /// Opens a reader on a stream and reads the header, without blocking on
    /// the stream.
    /// </summary>
    /// <exception cref="ArgumentException">The options are not valid.</exception>
    /// <exception cref="FormatException">The first rows break the format.</exception>
    internal static async ValueTask<CsvReader> OpenAsync(Stream stream, CsvOptions? options, bool leaveOpen,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= Defaults;

        CsvParser? parser = null;
        CsvReader? reader = null;
        try
        {
            (byte delimiter, IReadOnlyList<string>? columns) = Check(options);
            byte[] mark = new byte[2];
            int length = options.Encoding is null
                ? await stream.ReadAtLeastAsync(mark, mark.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false)
                : 0;
            parser = Open(stream, options.Encoding, leaveOpen, delimiter, mark.AsSpan(0, length));
            reader = new(parser);

            bool row = reader.BeginHeader(options, columns) && await reader.TakeRowAsync(cancellationToken).ConfigureAwait(false);
            reader.EndHeader(options, columns, row);
            return reader;
        }
        catch
        {
            // Gives back the scratch buffer a header name may have rented.
            reader?.Closing();

            if (parser is not null)
            {
                await parser.DisposeAsync().ConfigureAwait(false);
            }
            else if (!leaveOpen)
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }

            throw;
        }
    }

    /// <summary>The line of the file that the current row starts on, counted from 1.</summary>
    public long Line => _parser.RowLine;

    /// <summary>The number of columns.</summary>
    public override int FieldCount => _names.Length;

    /// <summary>The number of columns; a CSV file has no hidden ones.</summary>
    public override int VisibleFieldCount => _names.Length;

    /// <summary>Always 0: a CSV file has no nested results.</summary>
    public override int Depth => 0;

    /// <summary>
    /// Whether the file has at least one data row. Before the first
    /// <see cref="Read"/> this reads one row ahead, which <see cref="Read"/>
    /// then hands out. A property cannot be awaited: it reads the stream
    /// synchronously, where <see cref="ReadAsync"/> does not.
    /// </summary>
    public override bool HasRows
    {
        get
        {
            ThrowIfClosed();
            if (_rows > 0 || _peeked)
            {
                return true;
            }

            if (_ended)
            {
                return false;
            }

            _peeked = TakeRow();
            _ended = !_peeked;
            return _peeked;
        }
    }

    /// <summary>Whether the reader is closed.</summary>
    public override bool IsClosed => _closed;

    /// <summary>Always -1: reading a file changes no rows.</summary>
    public override int RecordsAffected => -1;

    /// <summary>The field of the current row in the column with this ordinal, as <see cref="GetValue"/> gives it.</summary>
    public override object this[int ordinal] => GetValue(ordinal);

    /// <summary>The field of the current row in the column with this name, as <see cref="GetValue"/> gives it.</summary>
    public override object this[string name] => GetValue(GetOrdinal(name));

    /// <summary>
    /// The types whose getters parse a field directly: bool, byte, short,
    /// int, long, float, double, decimal, DateTime, Guid, DateTimeOffset,
    /// DateOnly, TimeOnly and TimeSpan. The compiled mappers read members of
    /// these types with the typed getter or <see cref="GetFieldValue{T}"/>,
    /// not through a string.
    /// </summary>
    internal static bool Parses(Type type)
        => type == typeof(bool)
            || type == typeof(byte)
            || type == typeof(short)
            || type == typeof(int)
            || type == typeof(long)
            || type == typeof(float)
            || type == typeof(double)
            || type == typeof(decimal)
            || type == typeof(DateTime)
            || type == typeof(Guid)
            || type == typeof(DateTimeOffset)
#if !NETSTANDARD2_0
            || type == typeof(DateOnly)
            || type == typeof(TimeOnly)
#else
            || TextTypes.IsDateOrTime(type)
#endif
            || type == typeof(TimeSpan);

    /// <summary>Moves to the next row.</summary>
    /// <returns>False when there are no more rows.</returns>
    /// <exception cref="FormatException">The row breaks the format; the message names the line.</exception>
    public override bool Read()
    {
        ThrowIfClosed();
        if (_peeked)
        {
            _peeked = false;
            return OnRow();
        }

        _fields = 0;
        return !_ended && TakeRow() ? OnRow() : AtEnd();
    }

    /// <summary>
    /// Moves to the next row, reading the stream without blocking when the
    /// buffer holds no whole row. When it does, the call completes at once and
    /// allocates nothing.
    /// </summary>
    /// <returns>False when there are no more rows.</returns>
    public override Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<bool>(cancellationToken);
        }

        try
        {
            ThrowIfClosed();
            if (_peeked)
            {
                _peeked = false;
                OnRow();
                return True;
            }

            _fields = 0;
            if (_ended)
            {
                return False;
            }

            switch (_parser.TakeRow())
            {
                case CsvParser.Step.Row:
                    OnRow();
                    return True;

                case CsvParser.Step.End:
                    AtEnd();
                    return False;
            }
        }
        catch (Exception exception)
        {
            return Task.FromException<bool>(exception);
        }

        return ReadMoreAsync(cancellationToken);
    }

    /// <summary>Always false: a CSV file holds one result.</summary>
    public override bool NextResult() => false;

    /// <summary>The name of a column: as written in the header, from <see cref="CsvOptions.Columns"/>, or Column1, Column2 and so on.</summary>
    public override string GetName(int ordinal) => _names[ordinal];

    /// <summary>
    /// The ordinal of the column with this name: the one whose name is the
    /// same, else the first whose name differs only in case.
    /// </summary>
    /// <exception cref="IndexOutOfRangeException">No column has this name.</exception>
    public override int GetOrdinal(string name)
    {
        for (int i = 0; i < _names.Length; i++)
        {
            if (string.Equals(_names[i], name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        for (int i = 0; i < _names.Length; i++)
        {
            if (string.Equals(_names[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        throw new IndexOutOfRangeException($"The CSV file has no column named '{name}'.");
    }

    /// <summary>Always <see cref="string"/>: every field of a CSV file is text, which the typed getters parse.</summary>
    public override Type GetFieldType(int ordinal)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)ordinal, (uint)_names.Length, nameof(ordinal));
        return typeof(string);
    }

    /// <summary>Always "text".</summary>
    public override string GetDataTypeName(int ordinal)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)ordinal, (uint)_names.Length, nameof(ordinal));
        return "text";
    }

    /// <summary>
    /// Whether the field is null: empty and not in quotes. A quoted empty
    /// field (<c>""</c>) is an empty string.
    /// </summary>
    public override bool IsDBNull(int ordinal)
    {
        Check(ordinal);
        return _parser.IsNull(ordinal);
    }

    /// <summary>The field as a string, or <see cref="DBNull.Value"/> when it is null.</summary>
    public override object GetValue(int ordinal)
    {
        Check(ordinal);
        return _parser.IsNull(ordinal) ? DBNull.Value : Decode(Content(ordinal), ordinal);
    }

    /// <summary>Copies the fields of the current row into <paramref name="values"/>, as many as fit.</summary>
    /// <returns>The number of fields copied.</returns>
    public override int GetValues(object[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        int count = Math.Min(values.Length, _names.Length);
        for (int i = 0; i < count; i++)
        {
            values[i] = GetValue(i);
        }

        return count;
    }

    /// <summary>The field as it is in the file, without the quotes around it and with each doubled quote as one.</summary>
    public override string GetString(int ordinal) => Decode(Value(ordinal, nameof(String)), ordinal);

    /// <summary>The field as a bool: true or false in any case, or 1 or 0.</summary>
    public override bool GetBoolean(int ordinal)
    {
        ReadOnlySpan<byte> text = Typed(ordinal, nameof(Boolean));
        if (text.Length == 1)
        {
            if (text[0] == (byte)'1')
            {
                return true;
            }

            if (text[0] == (byte)'0')
            {
                return false;
            }
        }
        else if (Ascii.EqualsIgnoreCase(text, "true"u8))
        {
            return true;
        }
        else if (Ascii.EqualsIgnoreCase(text, "false"u8))
        {
            return false;
        }

        throw NotValid(ordinal, nameof(Boolean));
    }

    /// <summary>The field as a byte.</summary>
    public override byte GetByte(int ordinal)
        => byte.TryParse(Typed(ordinal, nameof(Byte)), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out byte value)
            ? value
            : throw NotValid(ordinal, nameof(Byte));

    /// <summary>The field as a short.</summary>
    public override short GetInt16(int ordinal)
        => short.TryParse(Typed(ordinal, nameof(Int16)), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out short value)
            ? value
            : throw NotValid(ordinal, nameof(Int16));

    /// <summary>The field as an int.</summary>
    public override int GetInt32(int ordinal)
        => int.TryParse(Typed(ordinal, nameof(Int32)), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value)
            ? value
            : throw NotValid(ordinal, nameof(Int32));

    /// <summary>The field as a long.</summary>
    public override long GetInt64(int ordinal)
        => long.TryParse(Typed(ordinal, nameof(Int64)), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value)
            ? value
            : throw NotValid(ordinal, nameof(Int64));

    /// <summary>
    /// The field as a float: digits with an optional point and exponent, no
    /// thousands separators. NaN, Infinity and -Infinity, as the invariant
    /// culture spells them, are read too.
    /// </summary>
    public override float GetFloat(int ordinal)
        => float.TryParse(Typed(ordinal, nameof(Single)),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out float value)
            ? value
            : throw NotValid(ordinal, nameof(Single));

    /// <summary>
    /// The field as a double: digits with an optional point and exponent, no
    /// thousands separators. NaN, Infinity and -Infinity, as the invariant
    /// culture spells them, are read too.
    /// </summary>
    public override double GetDouble(int ordinal)
        => double.TryParse(Typed(ordinal, nameof(Double)),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out double value)
            ? value
            : throw NotValid(ordinal, nameof(Double));

    /// <summary>The field as a decimal: digits with an optional point and exponent, no thousands separators.</summary>
    public override decimal GetDecimal(int ordinal)
    {
        ReadOnlySpan<byte> text = Typed(ordinal, nameof(Decimal));
        if (TryPlainDecimal(text, out decimal plain))
        {
            return plain;
        }

        return decimal.TryParse(text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out decimal value)
            ? value
            : throw NotValid(ordinal, nameof(Decimal));
    }

    /// <summary>
    /// A decimal written as most are: an optional sign, digits and at most one
    /// point, with no more than 18 digits, so that the digits fit a long. The
    /// result is what the general parser gives, zeros after the point kept.
    /// Anything else, zero included (its sign is the general parser's to
    /// decide), is left to that parser.
    /// </summary>
    private static bool TryPlainDecimal(ReadOnlySpan<byte> text, out decimal value)
    {
        value = default;
        int index = 0;
        bool negative = false;
        if (text.Length > 0 && (text[0] == (byte)'-' || text[0] == (byte)'+'))
        {
            negative = text[0] == (byte)'-';
            index = 1;
        }

        long digits = 0;
        int count = 0;
        int scale = -1;
        for (; index < text.Length; index++)
        {
            uint digit = (uint)(text[index] - '0');
            if (digit <= 9)
            {
                if (++count > 18)
                {
                    return false;
                }

                digits = (digits * 10) + digit;
                if (scale >= 0)
                {
                    scale++;
                }
            }
            else if (text[index] == (byte)'.' && scale < 0)
            {
                scale = 0;
            }
            else
            {
                return false;
            }
        }

        if (digits == 0)
        {
            return false;
        }

        value = new decimal((int)digits, (int)(digits >> 32), 0, negative, (byte)Math.Max(scale, 0));
        return true;
    }

    /// <summary>
    /// The field as a DateTime. A value that ends in Z or an offset comes out
    /// as UTC or local time, as <see cref="DateTimeStyles.RoundtripKind"/> says;
    /// one without comes out unspecified.
    /// </summary>
    public override DateTime GetDateTime(int ordinal)
    {
        ReadOnlySpan<byte> text = Typed(ordinal, nameof(DateTime));

        // The usual ISO 8601 forms are read from the bytes; one with an offset becomes local time, which the general parser works out.
        return IsoDate.TryParse(text, out long ticks, out IsoDate.Zone zone, out _) && zone != IsoDate.Zone.Offset
            ? new DateTime(ticks, zone == IsoDate.Zone.Utc ? DateTimeKind.Utc : DateTimeKind.Unspecified)
            : AnyDateTime(ordinal, text);
    }

    private DateTime AnyDateTime(int ordinal, ReadOnlySpan<byte> text)
    {
        Span<char> scratch = stackalloc char[CharScratch];
        return DateTime.TryParse(Chars(text, scratch, ordinal),CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind, out DateTime value)
            ? value
            : throw NotValid(ordinal, nameof(DateTime));
    }

    /// <summary>The field as a GUID, in any of the formats <see cref="Guid.Parse(string)"/> takes.</summary>
    public override Guid GetGuid(int ordinal)
    {
        ReadOnlySpan<byte> text = Typed(ordinal, nameof(Guid));

#if NET10_0_OR_GREATER
        if (Guid.TryParse(text, out Guid value))
        {
            return value;
        }
#else
        // Before .NET 10 a GUID is parsed from characters only.
        Span<char> scratch = stackalloc char[CharScratch];

        if (Guid.TryParse(Chars(text, scratch, ordinal), out Guid value))
        {
            return value;
        }
#endif

        throw NotValid(ordinal, nameof(Guid));
    }

    /// <summary>The field as one character; spaces are not removed.</summary>
    public override char GetChar(int ordinal)
    {
        ReadOnlySpan<byte> text = Value(ordinal, nameof(Char));
        Span<char> scratch = stackalloc char[4];
        if (text.Length is > 0 and <= 4)
        {
            ReadOnlySpan<char> chars = Chars(text, scratch, ordinal);
            if (chars.Length == 1)
            {
                return chars[0];
            }
        }

        throw NotValid(ordinal, nameof(Char));
    }

    /// <summary>Not supported: a CSV field is text. Use <see cref="GetString"/>.</summary>
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
        => throw new NotSupportedException("A CSV reader has no binary reads: a field is text. Use GetString.");

    /// <summary>Not supported: use <see cref="GetString"/>.</summary>
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
        => throw new NotSupportedException("A CSV reader does not read fields in parts. Use GetString.");

    /// <summary>
    /// The field as <typeparamref name="T"/>, parsed directly for every type
    /// the typed getters have and for <see cref="DateTimeOffset"/>,
    /// <see cref="T:System.DateOnly"/>, <see cref="T:System.TimeOnly"/> and <see cref="TimeSpan"/>,
    /// without boxing. <see cref="string"/> is <see cref="GetString"/> and
    /// <see cref="object"/> is <see cref="GetValue"/>.
    /// </summary>
    /// <exception cref="InvalidCastException">The field is null, or <typeparamref name="T"/> is none of these types.</exception>
    public override T GetFieldValue<T>(int ordinal)
    {
        // Each test is a constant for the JIT, so each T compiles to its one branch.
        if (typeof(T) == typeof(int))
        {
            int value = GetInt32(ordinal);
            return Unsafe.As<int, T>(ref value);
        }

        if (typeof(T) == typeof(long))
        {
            long value = GetInt64(ordinal);
            return Unsafe.As<long, T>(ref value);
        }

        if (typeof(T) == typeof(decimal))
        {
            decimal value = GetDecimal(ordinal);
            return Unsafe.As<decimal, T>(ref value);
        }

        if (typeof(T) == typeof(double))
        {
            double value = GetDouble(ordinal);
            return Unsafe.As<double, T>(ref value);
        }

        if (typeof(T) == typeof(DateTime))
        {
            DateTime value = GetDateTime(ordinal);
            return Unsafe.As<DateTime, T>(ref value);
        }

        if (typeof(T) == typeof(bool))
        {
            bool value = GetBoolean(ordinal);
            return Unsafe.As<bool, T>(ref value);
        }

        if (typeof(T) == typeof(Guid))
        {
            Guid value = GetGuid(ordinal);
            return Unsafe.As<Guid, T>(ref value);
        }

        if (typeof(T) == typeof(short))
        {
            short value = GetInt16(ordinal);
            return Unsafe.As<short, T>(ref value);
        }

        if (typeof(T) == typeof(byte))
        {
            byte value = GetByte(ordinal);
            return Unsafe.As<byte, T>(ref value);
        }

        if (typeof(T) == typeof(float))
        {
            float value = GetFloat(ordinal);
            return Unsafe.As<float, T>(ref value);
        }

        if (typeof(T) == typeof(DateTimeOffset))
        {
            DateTimeOffset value = GetDateTimeOffset(ordinal);
            return Unsafe.As<DateTimeOffset, T>(ref value);
        }

#if !NETSTANDARD2_0
        if (typeof(T) == typeof(DateOnly))
        {
            DateOnly value = GetDateOnly(ordinal);
            return Unsafe.As<DateOnly, T>(ref value);
        }

        if (typeof(T) == typeof(TimeOnly))
        {
            TimeOnly value = GetTimeOnly(ordinal);
            return Unsafe.As<TimeOnly, T>(ref value);
        }
#else
        if (TextTypes.IsDateOrTime(typeof(T)))
        {
            return GetDateOrTime<T>(ordinal);
        }
#endif

        if (typeof(T) == typeof(TimeSpan))
        {
            TimeSpan value = GetTimeSpan(ordinal);
            return Unsafe.As<TimeSpan, T>(ref value);
        }

        if (typeof(T) == typeof(string))
        {
            string value = GetString(ordinal);
            return Unsafe.As<string, T>(ref value);
        }

        if (typeof(T) == typeof(object))
        {
            object value = GetValue(ordinal);
            return Unsafe.As<object, T>(ref value);
        }

        Check(ordinal);
        throw new InvalidCastException(
            $"Line {Line}, column '{_names[ordinal]}': a CSV field cannot be read as {typeof(T).Name}. "
            + "Read it as a string, or as one of the types the typed getters parse.");
    }

    /// <summary>Enumerates the rows, each as an <see cref="System.Data.IDataRecord"/>.</summary>
    public override IEnumerator GetEnumerator() => new DbEnumerator(this);

    /// <summary>Closes the reader: the buffer goes back to the pool, and the stream is disposed unless it was to be left open.</summary>
    public override void Close()
    {
        if (!Closing())
        {
            return;
        }

        _parser.Dispose();
    }

    /// <summary>As <see cref="Close"/>, disposing the stream without blocking.</summary>
#if NETSTANDARD2_0
    public Task CloseAsync() => DisposeAsync().AsTask();

    /// <summary>As <see cref="Close"/>, disposing the stream without blocking.</summary>
    public ValueTask DisposeAsync() => Closing() ? _parser.DisposeAsync() : default;
#else
    public override Task CloseAsync() => DisposeAsync().AsTask();

    /// <summary>As <see cref="Close"/>, disposing the stream without blocking.</summary>
    public override ValueTask DisposeAsync() => Closing() ? _parser.DisposeAsync() : default;
#endif

    private DateTimeOffset GetDateTimeOffset(int ordinal)
    {
        ReadOnlySpan<byte> text = Typed(ordinal, nameof(DateTimeOffset));
        if (IsoDate.TryParse(text, out long ticks, out _, out int offsetMinutes))
        {
            // The moment must still be a date once the offset is taken off; the first and last days of the calendar are not.
            long offset = offsetMinutes * TimeSpan.TicksPerMinute;
            if (ticks - offset >= 0 && ticks - offset <= DateTime.MaxValue.Ticks)
            {
                return new DateTimeOffset(ticks, new TimeSpan(offset));
            }
        }

        // A value without an offset is taken as UTC, so that a file means the same on every machine.
        Span<char> scratch = stackalloc char[CharScratch];
        return DateTimeOffset.TryParse(Chars(text, scratch, ordinal),CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out DateTimeOffset value)
            ? value
            : throw NotValid(ordinal, nameof(DateTimeOffset));
    }

#if !NETSTANDARD2_0
    private DateOnly GetDateOnly(int ordinal)
    {
        ReadOnlySpan<byte> text = Typed(ordinal, nameof(DateOnly));
        if (text.Length == 10 && IsoDate.TryParse(text, out long ticks, out _, out _))
        {
            return DateOnly.FromDateTime(new DateTime(ticks));
        }

        Span<char> scratch = stackalloc char[CharScratch];
        return DateOnly.TryParse(Chars(text, scratch, ordinal),CultureInfo.InvariantCulture,
            DateTimeStyles.None, out DateOnly value)
            ? value
            : throw NotValid(ordinal, nameof(DateOnly));
    }

    private TimeOnly GetTimeOnly(int ordinal)
    {
        Span<char> scratch = stackalloc char[CharScratch];
        return TimeOnly.TryParse(Chars(Typed(ordinal, nameof(TimeOnly)), scratch, ordinal),CultureInfo.InvariantCulture,
            DateTimeStyles.None, out TimeOnly value)
            ? value
            : throw NotValid(ordinal, nameof(TimeOnly));
    }
#else
    /// <summary>The date or the time of day of the runtime, which this build knows by its name.</summary>
    private T GetDateOrTime<T>(int ordinal)
    {
        string text = Decode(Typed(ordinal, typeof(T).Name), ordinal);

        try
        {
            return Conversions.Parse<T>(text);
        }
        catch (FormatException)
        {
            throw NotValid(ordinal, typeof(T).Name);
        }
    }
#endif

    private TimeSpan GetTimeSpan(int ordinal)
    {
        Span<char> scratch = stackalloc char[CharScratch];
        return TimeSpan.TryParse(Chars(Typed(ordinal, nameof(TimeSpan)), scratch, ordinal),CultureInfo.InvariantCulture, out TimeSpan value)
            ? value
            : throw NotValid(ordinal, nameof(TimeSpan));
    }

    /// <summary>Takes the next row from the parser, filling its buffer as needed.</summary>
    private bool TakeRow()
    {
        while (true)
        {
            switch (_parser.TakeRow())
            {
                case CsvParser.Step.Row:
                    return true;

                case CsvParser.Step.End:
                    return false;

                default:
                    _parser.Fill();
                    break;
            }
        }
    }

    /// <summary>As <see cref="TakeRow"/>, reading the stream without blocking.</summary>
    private async ValueTask<bool> TakeRowAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            switch (_parser.TakeRow())
            {
                case CsvParser.Step.Row:
                    return true;

                case CsvParser.Step.End:
                    return false;

                default:
                    await _parser.FillAsync(cancellationToken).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>
    /// The first half of reading the header, the same for every way of
    /// opening: tells the parser how many fields to expect when the columns are
    /// given and a header is to be checked against them.
    /// </summary>
    /// <returns>Whether a row has to be taken: the header, or the first row of a file that says nothing else about its columns.</returns>
    private bool BeginHeader(CsvOptions options, IReadOnlyList<string>? columns)
    {
        if (options.HasHeader && columns is not null)
        {
            _parser.Expected = columns.Count;
        }

        return options.HasHeader || columns is null;
    }

    /// <summary>
    /// The second half: names the columns from the row that was taken, if one
    /// was. The parser then expects that many fields in every row.
    /// </summary>
    private void EndHeader(CsvOptions options, IReadOnlyList<string>? columns, bool row)
    {
        if (columns is not null)
        {
            _names = [.. columns];
        }
        else if (row && options.HasHeader)
        {
            _names = Names();
        }
        else if (row)
        {
            // Without a header the first row says how many columns there are; Read hands it out.
            _peeked = true;
            _names = new string[_parser.Count];
            for (int i = 0; i < _names.Length; i++)
            {
                _names[i] = string.Create(CultureInfo.InvariantCulture, $"Column{i + 1}");
            }
        }
        else
        {
            // An empty file, or one that is only line ends.
            _ended = true;
        }

        _parser.Expected = _names.Length;
    }

    private async Task<bool> ReadMoreAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            await _parser.FillAsync(cancellationToken).ConfigureAwait(false);
            switch (_parser.TakeRow())
            {
                case CsvParser.Step.Row:
                    return OnRow();

                case CsvParser.Step.End:
                    return AtEnd();
            }
        }
    }

    private bool OnRow()
    {
        _fields = _names.Length;
        _rows++;
        return true;
    }

    private bool AtEnd()
    {
        _fields = 0;
        _ended = true;
        return false;
    }

    /// <summary>Marks the reader closed and gives the scratch buffer back; false when it was closed already.</summary>
    private bool Closing()
    {
        if (_closed)
        {
            return false;
        }

        _closed = true;
        _fields = 0;
        _peeked = false;
        byte[] scratch = _scratch;
        if (scratch.Length > 0)
        {
            _scratch = [];
            ArrayPool<byte>.Shared.Return(scratch);
        }

        return true;
    }

    private void ThrowIfClosed()
    {
        if (_closed)
        {
            throw new InvalidOperationException("The CSV reader is closed.");
        }
    }

    /// <summary>Throws unless the reader is on a row that has a field at this ordinal.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Check(int ordinal)
    {
        if ((uint)ordinal >= (uint)_fields)
        {
            ThrowNoField(ordinal);
        }
    }

    private void ThrowNoField(int ordinal)
    {
        if (_fields == 0)
        {
            throw new InvalidOperationException(_closed
                ? "The CSV reader is closed."
                : "The CSV reader is not on a row: call Read first, and stop when it returns false.");
        }

        throw new IndexOutOfRangeException($"Line {Line}: there is no column {ordinal}; the file has {_fields} columns.");
    }

    /// <summary>The field, unescaped, for a getter: throws when it is null.</summary>
    private ReadOnlySpan<byte> Value(int ordinal, string type)
    {
        Check(ordinal);
        if (_parser.IsNull(ordinal))
        {
            throw new InvalidCastException(
                $"Line {Line}, column '{_names[ordinal]}': the field is null and cannot be read as {type}. Test IsDBNull first.");
        }

        return Content(ordinal);
    }

    /// <summary>The field for a typed getter: unescaped, without the spaces and tabs around it.</summary>
    private ReadOnlySpan<byte> Typed(int ordinal, string type)
    {
        ReadOnlySpan<byte> text = Value(ordinal, type);

        // Spaces around a value are rare: the two ends are looked at before anything is trimmed.
        return text.Length > 0 && (text[0] <= (byte)' ' || text[^1] <= (byte)' ') ? text.Trim(" \t"u8) : text;
    }

    /// <summary>The field's bytes, with each doubled quote as one.</summary>
    private ReadOnlySpan<byte> Content(int ordinal)
    {
        ReadOnlySpan<byte> raw = _parser.Raw(ordinal);
        return (_parser.Flags(ordinal) & CsvParser.Doubled) == 0 ? raw : Unescape(raw);
    }

    private ReadOnlySpan<byte> Unescape(ReadOnlySpan<byte> raw)
    {
        if (_scratch.Length < raw.Length)
        {
            byte[] old = _scratch;
            _scratch = ArrayPool<byte>.Shared.Rent(Math.Max(raw.Length, 256));
            if (old.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(old);
            }
        }

        // Inside a quoted field the parser lets quotes through only in pairs: keep the first of each.
        Span<byte> target = _scratch;
        int length = 0;
        int quote;
        while ((quote = raw.IndexOf(Quote)) >= 0)
        {
            raw[..(quote + 1)].CopyTo(target[length..]);
            length += quote + 1;
            raw = raw[(quote + 2)..];
        }

        raw.CopyTo(target[length..]);
        return target[..(length + raw.Length)];
    }

    /// <summary>The bytes of the field at this ordinal as a string.</summary>
    /// <exception cref="FormatException">The bytes are not UTF-8.</exception>
    private string Decode(ReadOnlySpan<byte> bytes, int ordinal)
    {
        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException exception)
        {
            throw NotUtf8(ordinal, exception);
        }
    }

    /// <summary>The field as characters for the parsers that take no bytes: in <paramref name="scratch"/> when it fits.</summary>
    /// <exception cref="FormatException">The bytes are not UTF-8.</exception>
    private ReadOnlySpan<char> Chars(ReadOnlySpan<byte> text, Span<char> scratch, int ordinal)
    {
        try
        {
            if (text.Length > scratch.Length)
            {
                return Utf8.GetString(text);
            }

            return scratch[..Utf8.GetChars(text, scratch)];
        }
        catch (DecoderFallbackException exception)
        {
            throw NotUtf8(ordinal, exception);
        }
    }

    /// <summary>
    /// The error for a field whose bytes are not UTF-8. While the header is
    /// read the names are not known yet, and the column is given by its position.
    /// </summary>
    private FormatException NotUtf8(int ordinal, DecoderFallbackException inner)
    {
        string column = ordinal < _names.Length ? $"'{_names[ordinal]}'" : (ordinal + 1).ToString(CultureInfo.InvariantCulture);
        return new FormatException(
            $"Line {Line}, column {column}: the field is not valid UTF-8. Name the file's encoding in CsvOptions.Encoding.", inner);
    }

    /// <summary>The error for a field that is not a valid <paramref name="type"/>, with the field's text cut to 50 characters.</summary>
    private FormatException NotValid(int ordinal, string type)
    {
        string text = Decode(Value(ordinal, type).Trim(" \t"u8), ordinal);
        if (text.Length > 50)
        {
            text = string.Concat(text.AsSpan(0, 50), "...");
        }

        return new FormatException($"Line {Line}, column '{_names[ordinal]}': '{text}' is not a valid {type}.");
    }

    /// <summary>
    /// Sets the stream up as UTF-8: a byte order mark for UTF-16, or an
    /// encoding in the options that is not UTF-8, makes it a stream that
    /// transcodes to UTF-8. A UTF-8 byte order mark is skipped by the parser.
    /// </summary>
    /// <param name="stream">The stream to read.</param>
    /// <param name="encoding">The encoding named in the options, or null.</param>
    /// <param name="leaveOpen">Whether the parser leaves the stream open when it is disposed.</param>
    /// <param name="delimiter">The delimiter byte.</param>
    /// <param name="mark">
    /// The first bytes of the stream, read to look for a UTF-16 mark: up to two,
    /// and none when the options name an encoding.
    /// </param>
    private static CsvParser Open(Stream stream, Encoding? encoding, bool leaveOpen, byte delimiter, ReadOnlySpan<byte> mark)
    {
        Encoding? source = null;

        if (encoding is null)
        {
            if (mark.Length == 2 && mark[0] == 0xFF && mark[1] == 0xFE)
            {
                source = Encoding.Unicode;
            }
            else if (mark.Length == 2 && mark[0] == 0xFE && mark[1] == 0xFF)
            {
                source = Encoding.BigEndianUnicode;
            }
        }
        else if (encoding.CodePage != Encoding.UTF8.CodePage)
        {
            source = encoding;
        }

        if (source is null)
        {
            return new CsvParser(stream, !leaveOpen, delimiter, mark);
        }

        // The UTF-16 mark has been read. A mark the transcoder lets through comes out as a UTF-8 one.
        Stream utf8 = Encoding.CreateTranscodingStream(stream, source, Encoding.UTF8, leaveOpen);
        return new CsvParser(utf8, true, delimiter, []);
    }

    /// <summary>The checks of the options that need no data, the same for reading and writing: the delimiter as a byte, and the column names.</summary>
    internal static (byte Delimiter, IReadOnlyList<string>? Columns) Check(CsvOptions options)
    {
        char delimiter = options.Delimiter;
        if (delimiter is not (> '\0' and < (char)128) or '"' or '\r' or '\n')
        {
            throw new ArgumentException(
                $"The delimiter must be one ASCII character other than a double quote or a line end; '{delimiter}' is not.",
                nameof(CsvOptions.Delimiter));
        }

        return ((byte)delimiter, Validate(options.Columns));
    }

    private static IReadOnlyList<string>? Validate(IReadOnlyList<string>? columns)
    {
        if (columns is null)
        {
            return null;
        }

        if (columns.Count == 0)
        {
            throw new ArgumentException("CsvOptions.Columns has no names. Give one name per column, or leave it null.",
                nameof(CsvOptions.Columns));
        }

        for (int i = 0; i < columns.Count; i++)
        {
            if (columns[i] is null)
            {
                throw new ArgumentException($"CsvOptions.Columns has no name at index {i}. Give one name per column.",
                    nameof(CsvOptions.Columns));
            }
        }

        return columns;
    }

    /// <summary>The fields of the row the parser holds, as column names: as written, with a null field as an empty name.</summary>
    private string[] Names()
    {
        string[] names = new string[_parser.Count];
        for (int i = 0; i < names.Length; i++)
        {
            names[i] = _parser.IsNull(i) ? "" : Decode(Content(i), i);
        }

        return names;
    }
}
