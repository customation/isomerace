using System.Data.Common;
using System.Runtime.CompilerServices;

namespace Customation.IsomerAce.Data;

/// <summary>
/// Reads CSV files: as a <see cref="CsvReader"/>, which is a
/// <see cref="DbDataReader"/> and so can be copied into a table, or as
/// objects: one per row, or one per key where the class is collected from
/// several rows. Both stream: a file of any size is read through one buffer,
/// and no row is kept. Of objects collected from several rows, the one being
/// made and the one last handed out are held, and one key per object handed out.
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
    /// <summary>Opens a CSV file and reads its header.</summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    /// <returns>A reader on the first row; disposing it closes the file.</returns>
    public static CsvReader Read(string path, CsvOptions? options = null)
        => new(OpenFile(path, FileOptions.SequentialScan), options, leaveOpen: false);

    /// <summary>Reads CSV from a stream, starting with its header.</summary>
    /// <param name="stream">The stream, read from where it is.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    /// <param name="leaveOpen">Whether the stream stays open when the reader is disposed.</param>
    public static CsvReader Read(Stream stream, CsvOptions? options = null, bool leaveOpen = false)
        => new(stream, options, leaveOpen);

    /// <summary>
    /// Reads a CSV file as objects, handed out as the file is read: one
    /// <typeparamref name="T"/> per row, or one per key where
    /// <typeparamref name="T"/> is collected from several rows. The file is
    /// opened when the enumeration starts and closed when it ends or is
    /// abandoned. Rows are mapped as the rows of a query are, see
    /// <see cref="Mapper{TTarget}"/>; each field is parsed as the type of the
    /// member it goes to.
    /// </summary>
    /// <remarks>
    /// Where <typeparamref name="T"/> is collected from several rows (a file
    /// that is a join, an order on each of its lines), the rows are folded as
    /// they are read: an order is handed out when the rows of the next order
    /// begin, and the last one when the file ends. The rows of one order must
    /// come together, in any order among themselves, and the orders need not be
    /// in order of their keys. The keys of the orders handed out are kept, one
    /// per order, and a key that comes again is an <see cref="InvalidOperationException"/>
    /// thrown from the enumeration at that row, after the orders before it.
    /// <c>Mapper&lt;T&gt;.MapAll(Csv.Read(path))</c> reads the whole file first and
    /// takes the rows in any order.
    /// </remarks>
    /// <param name="path">The file.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    public static IEnumerable<T> Read<T>(string path, CsvOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Rows<T>(path, null, options, leaveOpen: false);
    }

    /// <summary>
    /// Reads CSV from a stream as objects, as
    /// <see cref="Read{T}(string, CsvOptions)"/> does. The stream is read when
    /// the enumeration starts, so enumerate it once.
    /// </summary>
    /// <param name="stream">The stream, read from where it is.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    /// <param name="leaveOpen">Whether the stream stays open when the enumeration ends.</param>
    public static IEnumerable<T> Read<T>(Stream stream, CsvOptions? options = null, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return Rows<T>(null, stream, options, leaveOpen);
    }

    /// <summary>
    /// Reads a CSV file as objects, as
    /// <see cref="Read{T}(string, CsvOptions)"/> does, without blocking on the
    /// file: no read of it is synchronous, the header's included. The header is
    /// read when the enumeration starts.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static IAsyncEnumerable<T> ReadAsync<T>(string path, CsvOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return RowsAsync<T>(path, null, options, leaveOpen: false, cancellationToken);
    }

    /// <summary>
    /// Reads CSV from a stream as objects, as
    /// <see cref="Read{T}(string, CsvOptions)"/> does, without blocking on the
    /// stream: no read of it is synchronous, the header's included, so a request
    /// body can be read this way. The header is read when the enumeration starts,
    /// so enumerate it once.
    /// </summary>
    /// <param name="stream">The stream, read from where it is.</param>
    /// <param name="options">How the file is written; the defaults when null.</param>
    /// <param name="leaveOpen">Whether the stream stays open when the enumeration ends.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static IAsyncEnumerable<T> ReadAsync<T>(Stream stream, CsvOptions? options = null, bool leaveOpen = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return RowsAsync<T>(null, stream, options, leaveOpen, cancellationToken);
    }

    private static IEnumerable<T> Rows<T>(string? path, Stream? stream, CsvOptions? options, bool leaveOpen)
    {
        using CsvReader reader = path is null
            ? new CsvReader(stream!, options, leaveOpen)
            : new CsvReader(OpenFile(path, FileOptions.SequentialScan), options, leaveOpen: false);

        // A file without columns has no rows either (Read returns false or throws), so it needs no mapper.
        if (reader.FieldCount == 0)
        {
            reader.Read();
            yield break;
        }

        RowStream<T> rows = RowMappers<T>.Stream(reader);

        for (rows.Check(); reader.Read(); rows.Check())
        {
            if (rows.Row(reader, out T item))
            {
                yield return item;
            }
        }

        if (rows.End(out T last))
        {
            yield return last;
        }
    }

    private static async IAsyncEnumerable<T> RowsAsync<T>(string? path, Stream? stream, CsvOptions? options, bool leaveOpen,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // The header is read here, so that the open too takes no thread while the stream is slow.
        await using CsvReader reader = path is null
            ? await CsvReader.OpenAsync(stream!, options, leaveOpen, cancellationToken).ConfigureAwait(false)
            : await CsvReader.OpenAsync(OpenFile(path, FileOptions.SequentialScan | FileOptions.Asynchronous), options,
                leaveOpen: false, cancellationToken).ConfigureAwait(false);

        if (reader.FieldCount == 0)
        {
            await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            yield break;
        }

        RowStream<T> rows = RowMappers<T>.Stream(reader);

        for (rows.Check(); await reader.ReadAsync(cancellationToken).ConfigureAwait(false); rows.Check())
        {
            if (rows.Row(reader, out T item))
            {
                yield return item;
            }
        }

        if (rows.End(out T last))
        {
            yield return last;
        }
    }

    /// <summary>
    /// Opens a file for reading from start to end. FileStream's own buffer is
    /// turned off (a size of 1): the reader has its own, and reads into it directly.
    /// </summary>
    private static FileStream OpenFile(string path, FileOptions options)
        => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, options);
}
