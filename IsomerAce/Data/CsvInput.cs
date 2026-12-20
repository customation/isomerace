using System.Runtime.CompilerServices;

namespace IsomerAce.Data;

/// <summary>
/// CSV data with how it is written: what <see cref="Csv.File"/> and <see cref="Csv.From"/> give.
/// Hand it to <see cref="Mapper{TTarget}"/> for objects, to a connection's <c>BulkInsert</c>
/// to copy it into a table, or open it for the <see cref="CsvReader"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>Mapper&lt;T&gt;.Map(input)</c> gives the object of the first row, and the target type's
/// default for a file without rows. <c>MapAll</c> gives one object per row, or one per key where
/// the class is collected from several rows, which may come in any order. <c>Stream</c> and
/// <c>StreamAsync</c> hand the objects out as the file is read; there the rows of one object must
/// come together, in any order among themselves, and a key that comes again after its object was
/// handed out is an <see cref="InvalidOperationException"/> thrown at that row, after the objects
/// before it. Rows are mapped as the rows of a query are; each field is parsed as the type of the
/// member it goes to.
/// </para>
/// <para>
/// A file is opened by each read and closed when the read is done, also when it fails. A stream is
/// closed when the read is done, unless it was handed in to be left open.
/// </para>
/// </remarks>
public readonly struct CsvInput : IInput
{
    private readonly string? _path;
    private readonly Stream? _stream;
    private readonly CsvOptions? _options;
    private readonly bool _leaveOpen;

    internal CsvInput(string? path, Stream? stream, CsvOptions? options, bool leaveOpen)
    {
        _path = path;
        _stream = stream;
        _options = options;
        _leaveOpen = leaveOpen;
    }

    /// <summary>Opens the data and reads its header.</summary>
    /// <returns>A reader before the first row, which the caller disposes; disposing it closes a file it opened.</returns>
    /// <exception cref="InvalidOperationException">The input was not made by <see cref="Csv"/>.</exception>
    /// <exception cref="FormatException">The first rows break the format.</exception>
    public CsvReader Open()
    {
        if (_path is not null)
        {
            return new CsvReader(OpenFile(_path, FileOptions.SequentialScan), _options, leaveOpen: false);
        }

        return new CsvReader(Stream(), _options, _leaveOpen);
    }

    /// <summary>Opens the data and reads its header without blocking on it: no read of it is synchronous.</summary>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>A reader before the first row, which the caller disposes; disposing it closes a file it opened.</returns>
    /// <exception cref="InvalidOperationException">The input was not made by <see cref="Csv"/>.</exception>
    /// <exception cref="FormatException">The first rows break the format.</exception>
    public Task<CsvReader> OpenAsync(CancellationToken cancellationToken = default)
    {
        if (_path is not null)
        {
            return CsvReader.OpenAsync(OpenFile(_path, FileOptions.SequentialScan | FileOptions.Asynchronous), _options,
                leaveOpen: false, cancellationToken).AsTask();
        }

        return CsvReader.OpenAsync(Stream(), _options, _leaveOpen, cancellationToken).AsTask();
    }

    T IInput.Map<T>()
    {
        using CsvReader reader = Open();
        return HasColumns(reader) && reader.Read() ? Mapper<T>.Map(reader) : default!;
    }

    List<T> IInput.MapAll<T>()
    {
        using CsvReader reader = Open();
        return HasColumns(reader) ? Mapper<T>.MapAll(reader) : [];
    }

    IEnumerable<T> IInput.Stream<T>() => Rows<T>(this);

    async Task<List<T>> IInput.MapAllAsync<T>(CancellationToken cancellationToken)
    {
        // The header is read here, so that the open too takes no thread while the stream is slow.
        await using CsvReader reader = await OpenAsync(cancellationToken).ConfigureAwait(false);
        return await HasColumnsAsync(reader, cancellationToken).ConfigureAwait(false)
            ? await Mapper<T>.MapAllAsync(reader, cancellationToken).ConfigureAwait(false)
            : [];
    }

    IAsyncEnumerable<T> IInput.StreamAsync<T>(CancellationToken cancellationToken) => RowsAsync<T>(this, cancellationToken);

    /// <summary>The objects of the rows, the data opened at the first <c>MoveNext</c> and closed when the enumeration ends or is left.</summary>
    private static IEnumerable<T> Rows<T>(CsvInput input)
    {
        using CsvReader reader = input.Open();

        if (HasColumns(reader))
        {
            foreach (T item in Mapper<T>.Stream(reader))
            {
                yield return item;
            }
        }
    }

    /// <summary>As <see cref="Rows"/>, awaiting every read.</summary>
    private static async IAsyncEnumerable<T> RowsAsync<T>(CsvInput input, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await using CsvReader reader = await input.OpenAsync(cancellationToken).ConfigureAwait(false);

        if (await HasColumnsAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            await foreach (T item in Mapper<T>.StreamAsync(reader, cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// Whether the data has columns, and so rows to map. Data without columns has no rows either: it is read
    /// once all the same (which gives nothing, or throws where it breaks the format) and needs no mapper.
    /// </summary>
    private static bool HasColumns(CsvReader reader)
    {
        if (reader.FieldCount > 0)
        {
            return true;
        }

        reader.Read();
        return false;
    }

    /// <summary>As <see cref="HasColumns"/>, awaiting the read.</summary>
    private static async ValueTask<bool> HasColumnsAsync(CsvReader reader, CancellationToken cancellationToken)
    {
        if (reader.FieldCount > 0)
        {
            return true;
        }

        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        return false;
    }

    private Stream Stream()
        => _stream ?? throw new InvalidOperationException("This CsvInput holds no data. Make one with Csv.File or Csv.From.");

    /// <summary>
    /// Opens a file for reading from start to end. FileStream's own buffer is
    /// turned off (a size of 1): the reader has its own, and reads into it directly.
    /// </summary>
    private static FileStream OpenFile(string path, FileOptions options)
        => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, options);
}
