using System.Buffers;

namespace IsomerAce.Json;

/// <summary>
/// JSON as an input and as an output. <c>Json.From(...)</c> and <c>Json.File(path)</c> are JSON to read objects from with
/// <see cref="Mapper{TTarget}"/>; <c>Json.ToText()</c>, <c>Json.ToUtf8()</c> and <c>Json.To(...)</c> are where
/// <see cref="Mapper.Write{TSource, TResult}"/> and <see cref="Mapper.WriteAll{TSource, TResult}"/> write it.
/// Without a source or a target, <see cref="JsonSource.Default"/> reads and <see cref="JsonTarget.Default"/> writes.
/// </summary>
/// <remarks>
/// <code>
/// Order? order = Mapper&lt;Order&gt;.Map(Json.From(text));
/// List&lt;Order&gt; orders = Mapper&lt;Order&gt;.MapAll(Json.From(utf8));
/// string json = Mapper.Write(order, Json.ToText());
/// Mapper.WriteAll(orders, Json.To(stream));
/// </code>
/// </remarks>
public static class Json
{
    /// <summary>JSON text, as an input.</summary>
    /// <param name="json">The JSON text.</param>
    /// <param name="source">What reads it; null for <see cref="JsonSource.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
    public static JsonInput From(string json, JsonSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(json);
        return new JsonInput(json, default, source);
    }

    /// <summary>JSON in UTF-8, with or without a byte order mark, as an input. The bytes are read where they are, not copied.</summary>
    /// <param name="utf8">The JSON.</param>
    /// <param name="source">What reads it; null for <see cref="JsonSource.Default"/>.</param>
    public static JsonInput From(ReadOnlyMemory<byte> utf8, JsonSource? source = null) => new(null, utf8, source);

    /// <summary>
    /// JSON in UTF-8 read from a stream, with or without a byte order mark, as an input. The stream is read
    /// from where it is to its end when the input is read, and is not closed.
    /// </summary>
    /// <param name="utf8">The stream.</param>
    /// <param name="source">What reads it; null for <see cref="JsonSource.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    public static JsonInput From(Stream utf8, JsonSource? source = null)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return new JsonInput(utf8, default, source);
    }

    /// <summary>
    /// A file of JSON in UTF-8, with or without a byte order mark, as an input. The file is opened when the
    /// input is read and closed when that is done, also when the read fails: by <c>Mapper&lt;T&gt;.Map</c> and
    /// <c>Mapper&lt;T&gt;.MapAll</c> before they return, by <c>Mapper&lt;T&gt;.Stream</c> when the enumeration
    /// ends or is left. A read that is awaited opens the file for reads without blocking.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="source">What reads it; null for <see cref="JsonSource.Default"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or empty.</exception>
    public static JsonInput File(string path, JsonSource? source = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return JsonInput.OfFile(path, source);
    }

    /// <summary>
    /// The JSON as text: what <c>Mapper.Write(item, Json.ToText())</c> gives. One item is a JSON value, the
    /// items of <c>Mapper.WriteAll</c> a JSON array. The output is made once for each target, and a call
    /// allocates nothing of it.
    /// </summary>
    /// <param name="target">What writes it; null for <see cref="JsonTarget.Default"/>.</param>
    public static Output<string> ToText(JsonTarget? target = null) => (target ?? JsonTarget.Default).TextOutput;

    /// <summary>
    /// The JSON in UTF-8, in a new array: what <c>Mapper.Write(item, Json.ToUtf8())</c> gives. The output is
    /// made once for each target, and a call allocates nothing of it but the array.
    /// </summary>
    /// <param name="target">What writes it; null for <see cref="JsonTarget.Default"/>.</param>
    public static Output<byte[]> ToUtf8(JsonTarget? target = null) => (target ?? JsonTarget.Default).Utf8Output;

    /// <summary>
    /// The JSON in UTF-8, sent to a stream as it is written; the call gives the number of items written. The
    /// stream is not closed. Completed buffers are sent while the items are written, so memory is that of the
    /// largest token, not of the whole result. <c>Mapper.WriteAllAsync</c> reads a reader or an asynchronous
    /// sequence without blocking and sends what is written whenever it has grown to about 16 KB; an empty
    /// result is <c>[]</c>.
    /// </summary>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <param name="target">What writes it; null for <see cref="JsonTarget.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    public static Output<long> To(Stream utf8, JsonTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return new JsonStreamWrite(target ?? JsonTarget.Default, utf8);
    }

    /// <summary>The JSON in UTF-8, written to a buffer writer; the call gives the number of items written.</summary>
    /// <param name="utf8">Where the JSON goes.</param>
    /// <param name="target">What writes it; null for <see cref="JsonTarget.Default"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    public static Output<long> To(IBufferWriter<byte> utf8, JsonTarget? target = null)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return new JsonBufferWrite(target ?? JsonTarget.Default, utf8);
    }
}
