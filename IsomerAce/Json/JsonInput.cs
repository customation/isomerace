using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace IsomerAce.Json;

/// <summary>
/// JSON with the source that reads it: what <see cref="Json.From(string, JsonSource)"/>, the other forms of
/// <c>Json.From</c> and <see cref="Json.File"/> give, for <see cref="Mapper{TTarget}"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>Mapper&lt;T&gt;.Map(input)</c> reads the one document the JSON holds; a root that is JSON null gives
/// <c>default</c>. <c>MapAll</c> reads each element of the JSON array the document is. <c>Stream</c> and
/// <c>StreamAsync</c> hand the elements of the array out one at a time as they are read: from a stream, an
/// element is mapped as soon as it is whole, and nothing but the bytes not yet used is kept, so a stream of
/// any length needs the memory of its largest element. A failure in the JSON, or in an element, then comes
/// when that element is reached, after the elements before it.
/// </para>
/// <para>
/// The JSON is UTF-8 with or without a byte order mark, or text. A stream is read to its end and is not
/// closed: it stays the caller's. Reads that are awaited make no synchronous read of the stream. A file is
/// opened by each read and closed when the read is done, also when it fails; where the elements are handed
/// out one at a time, it is opened at the first <c>MoveNext</c> and closed when the enumeration ends or is left.
/// </para>
/// </remarks>
public readonly struct JsonInput : IInput
{
    // The text, the stream or the file; null where the JSON is the bytes.
    private readonly object? _data;
    private readonly ReadOnlyMemory<byte> _utf8;
    private readonly JsonSource? _source;

    internal JsonInput(object? data, ReadOnlyMemory<byte> utf8, JsonSource? source)
    {
        _data = data;
        _utf8 = utf8;
        _source = source;
    }

    /// <summary>The JSON of a file, which each read opens and closes.</summary>
    internal static JsonInput OfFile(string path, JsonSource? source) => new(new JsonFile(path), default, source);

    private JsonSource Source => _source ?? JsonSource.Default;

    T IInput.Map<T>() => _data switch
    {
        string json => Source.Read<T>(json)!,
        Stream stream => Source.Read<T>(stream)!,
        JsonFile file => One<T>(Source, file),
        _ => Source.Read<T>(_utf8.Span)!,
    };

    List<T> IInput.MapAll<T>() => _data switch
    {
        string json => Source.ReadAll<T>(json),
        Stream stream => Source.ReadAll<T>(stream),
        JsonFile file => All<T>(Source, file),
        _ => Source.ReadAll<T>(_utf8.Span),
    };

    IEnumerable<T> IInput.Stream<T>()
        => _data is JsonFile file ? Elements<T>(Source, file) : Source.Stream<T>(_data as Stream ?? Bytes());

    Task<List<T>> IInput.MapAllAsync<T>(CancellationToken cancellationToken)
    {
        if (_data is Stream stream)
        {
            return Source.ReadAllAsync<T>(stream, cancellationToken);
        }

        if (_data is JsonFile file)
        {
            return AllAsync<T>(Source, file, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(((IInput)this).MapAll<T>());
    }

    IAsyncEnumerable<T> IInput.StreamAsync<T>(CancellationToken cancellationToken)
        => _data is JsonFile file
            ? ElementsAsync<T>(Source, file, cancellationToken)
            : Source.StreamAsync<T>(_data as Stream ?? Bytes(), cancellationToken);

    private static T One<T>(JsonSource source, JsonFile file)
    {
        using FileStream stream = file.Open(FileOptions.SequentialScan);
        return source.Read<T>(stream)!;
    }

    private static List<T> All<T>(JsonSource source, JsonFile file)
    {
        using FileStream stream = file.Open(FileOptions.SequentialScan);
        return source.ReadAll<T>(stream);
    }

    private static async Task<List<T>> AllAsync<T>(JsonSource source, JsonFile file, CancellationToken cancellationToken)
    {
        using FileStream stream = file.Open(FileOptions.SequentialScan | FileOptions.Asynchronous);
        return await source.ReadAllAsync<T>(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The elements of the file's array, the file opened at the first <c>MoveNext</c> and closed when the enumeration ends or is left.</summary>
    private static IEnumerable<T> Elements<T>(JsonSource source, JsonFile file)
    {
        using FileStream stream = file.Open(FileOptions.SequentialScan);

        foreach (T item in source.Stream<T>(stream))
        {
            yield return item;
        }
    }

    /// <summary>As <see cref="Elements"/>, awaiting every read.</summary>
    private static async IAsyncEnumerable<T> ElementsAsync<T>(JsonSource source, JsonFile file, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using FileStream stream = file.Open(FileOptions.SequentialScan | FileOptions.Asynchronous);

        await foreach (T item in source.StreamAsync<T>(stream, cancellationToken).ConfigureAwait(false))
        {
            yield return item;
        }
    }

    /// <summary>
    /// The JSON in memory as a stream to read it from, handed out as the elements of a stream are: the bytes of
    /// an array are not copied, and text is copied once into UTF-8. A stream over memory holds nothing to close.
    /// </summary>
    private MemoryStream Bytes()
    {
        if (_data is string json)
        {
            return JsonSource.Utf8Of(json);
        }

        return MemoryMarshal.TryGetArray(_utf8, out ArraySegment<byte> segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(_utf8.ToArray(), writable: false);
    }

    /// <summary>A file named as where the JSON is, told apart from JSON text by its class.</summary>
    private sealed class JsonFile(string path)
    {
        /// <summary>
        /// Opens the file for reading from start to end. FileStream's own buffer is turned off (a size of 1):
        /// the source reads in blocks of its own.
        /// </summary>
        public FileStream Open(FileOptions options)
            => new(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1, options);
    }
}
