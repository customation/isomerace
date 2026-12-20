using System.Data.Common;

namespace IsomerAce.Data;

/// <summary>
/// CSV data, as an input: <c>Csv.File(path)</c> or <c>Csv.From(stream)</c>.
/// <see cref="Mapper{TTarget}"/> reads objects from it, one per row or one per
/// key where the class is collected from several rows; a connection's
/// <c>BulkInsert</c> copies it into a table; <see cref="CsvInput.Open"/> gives
/// the <see cref="CsvReader"/>, which is a <see cref="DbDataReader"/>. Every way
/// streams: a file of any size is read through one buffer, and no row is kept.
/// Of objects collected from several rows while they are handed out, the one
/// being made is held, and one key per object handed out.
/// </summary>
/// <remarks>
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
}
