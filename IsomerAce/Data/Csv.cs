using System.Buffers;
using System.Data.Common;

namespace IsomerAce.Data;

/// <summary>
/// CSV as an input and as an output. <c>Csv.File(path)</c> and <c>Csv.From(stream)</c> are data to read;
/// <c>Csv.ToText()</c>, <c>Csv.ToUtf8()</c>, <c>Csv.To(...)</c> and <c>Csv.ToFile(path)</c> are where
/// <see cref="Mapper.Write{TSource, TResult}"/>, <see cref="Mapper.WriteAll{TSource, TResult}"/> and
/// <see cref="Mapper.WriteAllAsync{TSource, TResult}"/> write it.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Mapper{TTarget}"/> reads objects from it, one per row or one per
/// key where the class is collected from several rows; a connection's
/// <c>BulkInsert</c> copies it into a table; <see cref="CsvInput.Open"/> gives
/// the <see cref="CsvReader"/>, which is a <see cref="DbDataReader"/>. Every way
/// streams: a file of any size is read through one buffer, and no row is kept.
/// Of objects collected from several rows while they are handed out, the one
/// being made is held, and one key per object handed out.
/// </para>
/// <para>The format is that of RFC 4180, with the usual leniencies:</para>
/// <list type="bullet">
/// <item>Fields are separated by the delimiter, a comma unless
/// <see cref="CsvOptions.Delimiter"/> says otherwise. Rows end with LF, CRLF
/// or a lone CR; the last row needs no line end. A line that is completely
/// empty is skipped.</item>
/// <item>A field that starts with a double quote is quoted: it runs to the
/// closing quote, may hold delimiters and line ends, and two quotes inside it
/// stand for one. After the closing quote only the delimiter, a line end or
/// the end of the file may follow. A quote inside a field that does not start
/// with one is an ordinary character.</item>
/// <item>An empty field without quotes is null: <see cref="DbDataReader.IsDBNull"/>
/// is true and <see cref="DbDataReader.GetValue"/> gives <see cref="DBNull.Value"/>.
/// A quoted empty field (<c>""</c>) is the empty string. This is the
/// convention of PostgreSQL's COPY.</item>
/// <item>Every row must have as many fields as the header, or as
/// <see cref="CsvOptions.Columns"/>, or as the first row when there is
/// neither. A row with more or fewer is a <see cref="FormatException"/>: the
/// files are loaded into databases, where a shifted column is worse than an
/// error.</item>
/// <item>Header names are taken as written, spaces included. Without a header
/// and without <see cref="CsvOptions.Columns"/> the columns are named
/// Column1, Column2 and so on.</item>
/// <item>The file is UTF-8 unless <see cref="CsvOptions.Encoding"/> says
/// otherwise; a byte order mark for UTF-8 is skipped, and one for UTF-16
/// (little or big endian) is followed. Bytes that are not valid UTF-8
/// are a <see cref="FormatException"/> naming the line and the column, not
/// replacement characters: a file in another encoding needs it named.</item>
/// </list>
/// <para>
/// Numbers, dates and times are parsed with the invariant culture: a point
/// before the decimals, no thousands separators, dates as ISO 8601
/// (<c>2026-01-02</c>, <c>2026-01-02T03:04:05Z</c>). Errors name the line of
/// the file, and the column where there is one.
/// </para>
/// <para>
/// What is written is read back equal by the same options, with these exceptions: without a
/// header, <see cref="CsvOptions.Columns"/> must say the names; an object inside an object that holds
/// nothing but nulls comes back as null.
/// </para>
/// <list type="bullet">
/// <item>The columns are the members of an object, the columns of a reader or
/// a table, or the keys of a dictionary, in their own order. An object inside
/// an object is written in its place (<c>AddressCity</c>), and two members that
/// give one name so are refused with an <see cref="InvalidOperationException"/>
/// unless <see cref="CsvOptions.Columns"/> gives the names; a collection inside
/// an item is left out, and so is a <c>byte[]</c> unless a conversion of it to
/// text is registered. One in a member or a column declared as <see cref="object"/>
/// has a place in the header, and its row is refused. A row with the names in another
/// order than the header is written in the header's. A single value is a row of one
/// field, where <see cref="CsvOptions.Columns"/> has one name, or has none and there is no header.</item>
/// <item>A header comes first unless <see cref="CsvOptions.HasHeader"/> is
/// false, with the names of <see cref="CsvOptions.Columns"/> where they are
/// given. Rows that are none give the header alone, where their type, their
/// reader or <see cref="CsvOptions.Columns"/> says the names.</item>
/// <item>Every line ends with CRLF. A text is quoted where it holds the
/// delimiter, a quote or a line end. Null is an empty field and the empty
/// string is <c>""</c>.</item>
/// <item>Numbers have as many digits as it takes to read the same number
/// back, dates are ISO 8601, an enum is its name, and <c>bool</c> is true or
/// false.</item>
/// <item>A null item, an item that is itself a collection, a single value without a name, a row that lacks a name of
/// the header or has one more, a null in a file of one column, a character the
/// encoding does not have and a text that is not valid UTF-16 (half of a
/// surrogate pair) are an <see cref="InvalidOperationException"/> that names
/// the row, or the header.</item>
/// <item>The file is UTF-8 without a byte order mark. An encoding named in
/// <see cref="CsvOptions.Encoding"/> is used with its mark, if it has one.</item>
/// </list>
/// </remarks>
public static class Csv
{
    /// <summary>
    /// A CSV file, as an input. The file is opened when the input is read and
    /// closed when that is done, also when the read fails: by <c>Mapper&lt;T&gt;.MapAll</c>
    /// before it returns, by <c>Mapper&lt;T&gt;.Stream</c> when the enumeration ends
    /// or is left. A read that is awaited opens the file for reads without blocking.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty.</exception>
    public static CsvInput File(string path, CsvOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return new CsvInput(path, null, options, leaveOpen: false);
    }

    /// <summary>
    /// CSV in a stream, as an input, read from where the stream is. A read that is
    /// awaited makes no synchronous read of the stream, the header's included, so a
    /// request body can be read so. The stream is read once: read the input once.
    /// </summary>
    /// <param name="stream">The stream.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    /// <param name="leaveOpen">Whether the stream stays open when the input has been read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    public static CsvInput From(Stream stream, CsvOptions? options = null, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new CsvInput(null, stream, options, leaveOpen);
    }

    /// <summary>
    /// The CSV as text: what <c>Mapper.WriteAll(items, Csv.ToText())</c> gives, a header and a line for each
    /// item. The options are taken as they are when the output is made; their encoding is not looked at.
    /// </summary>
    /// <param name="options">How it is written; the defaults when null.</param>
    /// <exception cref="ArgumentException">The options are not valid.</exception>
    public static Output<string> ToText(CsvOptions? options = null)
        => options is null ? CsvTextOutput.Default : new CsvTextOutput(CsvFormat.OfText(options));

    /// <summary>The CSV in UTF-8, in a new array.</summary>
    /// <param name="options">How it is written; the defaults when null.</param>
    /// <exception cref="ArgumentException">The options are not valid, or name an encoding that is not UTF-8.</exception>
    public static Output<byte[]> ToUtf8(CsvOptions? options = null)
        => options is null ? CsvUtf8Output.Default : new CsvUtf8Output(CsvFormat.OfUtf8(options));

    /// <summary>
    /// The CSV, sent to a stream as it is written; the call gives the number of rows, the header not counted.
    /// The stream is not closed. What is written is sent whenever it has grown to about 16 KB, so memory is
    /// that of the longest row, not of the whole result. <c>Mapper.WriteAllAsync</c> makes no synchronous
    /// write or flush of the stream, so a response body can be written so.
    /// </summary>
    /// <param name="stream">Where the CSV goes.</param>
    /// <param name="options">How it is written; the defaults when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null.</exception>
    /// <exception cref="ArgumentException">The options are not valid.</exception>
    public static Output<long> To(Stream stream, CsvOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new CsvStreamWrite(CsvFormat.Of(options), stream);
    }

    /// <summary>The CSV in UTF-8, written to a buffer writer; the call gives the number of rows, the header not counted.</summary>
    /// <param name="utf8">Where the CSV goes.</param>
    /// <param name="options">How it is written; the defaults when null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    /// <exception cref="ArgumentException">The options are not valid, or name an encoding that is not UTF-8.</exception>
    public static Output<long> To(IBufferWriter<byte> utf8, CsvOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return new CsvBufferWrite(CsvFormat.OfUtf8(options), utf8);
    }

    /// <summary>
    /// The CSV in a file; the call gives the number of rows, the header not counted. Each call replaces the
    /// file and closes it. If the write fails the file is deleted: half of one looks like a whole one. The file
    /// is opened when the first row is whole and the encoding has its characters and the header's, so a call that
    /// fails before that leaves the file that is there.
    /// A write that is awaited opens the file for writes without blocking.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How it is written; the defaults when null.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty, or the options are not valid.</exception>
    public static Output<long> ToFile(string path, CsvOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return new CsvFileWrite(CsvFormat.Of(options), path);
    }
}
