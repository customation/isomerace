using System.Buffers;
using System.Data;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// Reads objects from JSON: a <see cref="Source{TItem}"/> whose item is a
/// <see cref="JsonElement"/>. The properties of a JSON object are its values, a
/// property that is an object is an object member, and an array is a
/// collection.
/// </summary>
/// <remarks>
/// <para>
/// A member is read from the property that has its name, exactly as written
/// (also one of its <see cref="SourceNameAttribute"/> names), else as the
/// naming policy gives it (<c>CamelCase</c> for <see cref="Default"/>). A
/// property that is absent or JSON null leaves the member as the constructor
/// made it. A value of the wrong kind, or out of range, is a
/// <see cref="System.Data.DataException"/> that names the property and the member.
/// </para>
/// <para>
/// Numbers are read as the type the member has, from a JSON number only. An
/// enum is its number, or its name in any case. A <c>Dictionary&lt;string, V&gt;</c>
/// (also as <c>IDictionary</c> or <c>IReadOnlyDictionary</c>) is read from a
/// JSON object, each property an entry. A <see cref="JsonElement"/> or
/// <see cref="object"/> member, and a collection of them, gets elements that
/// stay usable after the document they came from is gone.
/// </para>
/// <para>
/// Registered with <see cref="MapperSources.Add{TItem}"/>, or not: without a
/// registration of its own, <see cref="Default"/> is what reads a
/// <see cref="JsonElement"/> when one is mapped.
/// </para>
/// </remarks>
public sealed class JsonSource : Source<JsonElement>
{
    private readonly JsonNamingPolicy? _naming;

    /// <summary>Reads each member from the property of its own name, else from the one in camel case.</summary>
    public JsonSource()
        : this(JsonNamingPolicy.CamelCase)
    {
    }

    /// <summary>Reads each member from the property of its own name, else from the one the policy gives.</summary>
    /// <param name="naming">How a member's name is changed to the form the JSON has; null to read the member's own name only.</param>
    public JsonSource(JsonNamingPolicy? naming)
    {
        _naming = naming;

        Convert<JsonElement, bool>(static element => element.GetBoolean());
        Convert<JsonElement, int>(static element => element.GetInt32());
        Convert<JsonElement, long>(static element => element.GetInt64());
        Convert<JsonElement, double>(static element => element.GetDouble());
        Convert<JsonElement, decimal>(static element => element.GetDecimal());
        Convert<JsonElement, uint>(static element => element.GetUInt32());
        Convert<JsonElement, ulong>(static element => element.GetUInt64());
        Convert<JsonElement, short>(static element => element.GetInt16());
        Convert<JsonElement, ushort>(static element => element.GetUInt16());
        Convert<JsonElement, byte>(static element => element.GetByte());
        Convert<JsonElement, sbyte>(static element => element.GetSByte());
        Convert<JsonElement, float>(static element => element.GetSingle());
        Convert<JsonElement, string>(static element => element.GetString()!);
        Convert<JsonElement, char>(JsonReads.Character);
        Convert<JsonElement, Guid>(static element => element.GetGuid());
        Convert<JsonElement, DateTime>(static element => element.GetDateTime());
        Convert<JsonElement, DateTimeOffset>(static element => element.GetDateTimeOffset());
        Convert<JsonElement, TimeSpan>(JsonReads.Duration);
        Convert<JsonElement, byte[]>(static element => element.GetBytesFromBase64());
        Convert<JsonElement, Uri>(JsonReads.Address);
        Convert<JsonElement, Version>(JsonReads.Release);
#if NET
        Convert<JsonElement, DateOnly>(JsonReads.Date);
        Convert<JsonElement, TimeOnly>(JsonReads.Time);
#endif

        // What is kept of the document is a copy: the document is disposed when the read is done.
        Convert<JsonElement, JsonElement>(JsonReads.Clone);
        Convert<JsonElement, object>(JsonReads.CloneAsObject);

        // An array is the sequence of its elements and an object the sequence of its entries, which the engine builds collections and dictionaries from.
        Convert<JsonElement, JsonArrayItems>(static element => new JsonArrayItems(element));
        Convert<JsonElement, JsonObjectEntries>(static element => new JsonObjectEntries(element));
        Convert<JsonElement>(JsonShapes.For);
    }

    /// <summary>The source with the default naming: members under their own name, else in camel case.</summary>
    public static JsonSource Default { get; } = new();

    /// <summary>The properties of the JSON object.</summary>
    public override string Description => "the properties of the JSON object";

    /// <summary>False: a property is looked for under each name given, so no name can be told from a prefix.</summary>
    public override bool PrefixedValues => false;

    /// <inheritdoc/>
    protected override SourceValue<JsonElement>? Find(IReadOnlyList<string> names)
    {
        JsonKeys keys = new(names, _naming);

        return Try<JsonKeys, JsonElement>(Property, keys, $"Property '{keys.Display}'");
    }

    /// <summary>A JSON null item.</summary>
    protected override bool IsNull(JsonElement item) => item.ValueKind == JsonValueKind.Null;

    /// <summary>An item that is no JSON object, which is not read as one with nothing in it.</summary>
    protected override string? NotAnObject(JsonElement item)
        => item.ValueKind == JsonValueKind.Object ? null : $"A JSON object is wanted, and this is a JSON {JsonReads.KindName(item.ValueKind)}.";

    /// <summary>Whether the member is read: not one that <c>[JsonIgnore]</c> leaves out.</summary>
    protected override bool Includes(MemberInfo member) => !JsonAttributes.Ignored(member, reading: true);

    /// <summary>The names of the member: the one <c>[JsonPropertyName]</c> gives, exactly, then the names the engine has for it other than its own.</summary>
    protected override IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names)
    {
        if (JsonAttributes.Name(member) is not { } exact)
        {
            return names;
        }

        List<string> given = [JsonKeys.Exact(exact)];

        foreach (string name in names)
        {
            if (name != member.Name)
            {
                given.Add(name);
            }
        }

        return given;
    }

    /// <summary>
    /// Maps one JSON document, the text of which is <paramref name="json"/>.
    /// A root that is JSON null gives <c>default</c>.
    /// </summary>
    /// <typeparam name="T">What the root is read as: an object, a record, a single value, or a collection of them.</typeparam>
    /// <param name="json">The JSON text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> cannot be built from the source.</exception>
    /// <exception cref="System.Data.DataException">A value cannot be read as the member it is for.</exception>
    public T? Read<T>(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        using JsonDocument document = JsonDocument.Parse(json);
        return Root<T>(document.RootElement);
    }

    /// <summary>Maps one JSON document in UTF-8, with or without a byte order mark. A root that is JSON null gives <c>default</c>.</summary>
    /// <typeparam name="T">What the root is read as.</typeparam>
    /// <param name="utf8">The JSON.</param>
    /// <exception cref="JsonException">The bytes are not JSON.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> cannot be built from the source.</exception>
    /// <exception cref="System.Data.DataException">A value cannot be read as the member it is for.</exception>
    public T? Read<T>(ReadOnlySpan<byte> utf8)
    {
        byte[] held = Hold(utf8, out int length);

        try
        {
            using JsonDocument document = JsonDocument.Parse(held.AsMemory(0, length));
            return Root<T>(document.RootElement);
        }
        finally
        {
            Release(held, length);
        }
    }

    /// <summary>
    /// Maps one JSON document read from <paramref name="utf8"/> to its end. The
    /// stream is not closed. A root that is JSON null gives <c>default</c>.
    /// </summary>
    /// <typeparam name="T">What the root is read as.</typeparam>
    /// <param name="utf8">The stream the JSON is read from, with or without a byte order mark.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    /// <exception cref="JsonException">The stream does not hold JSON.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> cannot be built from the source.</exception>
    /// <exception cref="System.Data.DataException">A value cannot be read as the member it is for.</exception>
    public T? Read<T>(Stream utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);

        using JsonDocument document = JsonDocument.Parse(utf8);
        return Root<T>(document.RootElement);
    }

    /// <summary>Maps each element of the JSON array in <paramref name="json"/>.</summary>
    /// <typeparam name="T">What each element is read as.</typeparam>
    /// <param name="json">The JSON text: an array.</param>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is null.</exception>
    /// <exception cref="JsonException">The text is not JSON.</exception>
    /// <exception cref="InvalidOperationException">The root is not an array, or <typeparamref name="T"/> cannot be built from the source.</exception>
    /// <exception cref="System.Data.DataException">A value cannot be read as the member it is for.</exception>
    public List<T> ReadAll<T>(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        using JsonDocument document = JsonDocument.Parse(json);
        return Elements<T>(document.RootElement);
    }

    /// <summary>Maps each element of the JSON array in <paramref name="utf8"/>, with or without a byte order mark.</summary>
    /// <typeparam name="T">What each element is read as.</typeparam>
    /// <param name="utf8">The JSON: an array.</param>
    /// <exception cref="JsonException">The bytes are not JSON.</exception>
    /// <exception cref="InvalidOperationException">The root is not an array, or <typeparamref name="T"/> cannot be built from the source.</exception>
    /// <exception cref="System.Data.DataException">A value cannot be read as the member it is for.</exception>
    public List<T> ReadAll<T>(ReadOnlySpan<byte> utf8)
    {
        byte[] held = Hold(utf8, out int length);

        try
        {
            using JsonDocument document = JsonDocument.Parse(held.AsMemory(0, length));
            return Elements<T>(document.RootElement);
        }
        finally
        {
            Release(held, length);
        }
    }

    /// <summary>
    /// Maps each element of the JSON array in <paramref name="utf8"/>, one at a
    /// time as the stream is read: the stream is read in blocks, an element is
    /// mapped and handed out as soon as it is whole, and nothing but the bytes
    /// not yet used is kept, so a file of any length needs the memory of its
    /// largest element.
    /// </summary>
    /// <remarks>
    /// The method that maps is compiled when this is called; the stream is read
    /// when the result is enumerated. The stream is not closed. A failure in the
    /// JSON, or in an element, comes when that element is reached, after the
    /// elements before it.
    /// </remarks>
    /// <typeparam name="T">What each element is read as.</typeparam>
    /// <param name="utf8">The stream the JSON is read from: an array, with or without a byte order mark.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> cannot be built from the source; or, when enumerating, the root is not an array.
    /// </exception>
    /// <exception cref="JsonException">When enumerating: the stream does not hold JSON, or has content after the array.</exception>
    public IEnumerable<T> ReadAll<T>(Stream utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return Streamed(utf8, For<T>());
    }

    /// <summary>
    /// As <see cref="ReadAll{T}(Stream)"/>, reading the stream without blocking.
    /// </summary>
    /// <typeparam name="T">What each element is read as.</typeparam>
    /// <param name="utf8">The stream the JSON is read from: an array, with or without a byte order mark.</param>
    /// <param name="cancellation">Stops the reading: an <see cref="OperationCanceledException"/> comes when it is next waited on.</param>
    /// <exception cref="ArgumentNullException"><paramref name="utf8"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> cannot be built from the source; or, when enumerating, the root is not an array.
    /// </exception>
    /// <exception cref="JsonException">When enumerating: the stream does not hold JSON, or has content after the array.</exception>
    public IAsyncEnumerable<T> ReadAllAsync<T>(Stream utf8, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return StreamedAsync(utf8, For<T>(), cancellation);
    }

    /// <summary>The property of an item the engine has found to be an object.</summary>
    private static bool Property(JsonElement item, JsonKeys keys, out JsonElement value)
    {
        foreach (byte[] name in keys.Utf8)
        {
            if (item.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null)
            {
                return true;
            }
        }

        value = default;
        return false;
    }

    private T? Root<T>(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Null)
        {
            return default;
        }

        // The document is disposed when the read is done, and an element in the result must outlive it: the conversion clones them.
        return Reading<T>(root, For<T>(), -1);
    }

    private List<T> Elements<T>(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            throw NotAnArray(JsonReads.KindName(root.ValueKind));
        }

        Func<JsonElement, T> read = For<T>();
        List<T> items = new(root.GetArrayLength());
        int index = 0;

        foreach (JsonElement element in root.EnumerateArray())
        {
            items.Add(Reading(element, read, index));
            index++;
        }

        return items;
    }

    /// <summary>
    /// Reads one element, the root (<paramref name="index"/> below 0) or an element of the root array. What
    /// the source's own methods report passes as it is; any other failure of the read is reported as one.
    /// </summary>
    private T Reading<T>(JsonElement element, Func<JsonElement, T> read, int index)
    {
        try
        {
            return read(element);
        }
        catch (DataException failure) when (index >= 0 && WholeItemOf(failure) is { } target)
        {
            throw Failed(failure.InnerException!, $"Element {index} of the JSON array could not be read into {target}");
        }
        catch (Exception error) when (error is not DataException)
        {
            throw Failed(
                error,
                index < 0
                    ? $"The JSON could not be read into {typeof(T).Name}"
                    : $"Element {index} of the JSON array could not be read into {typeof(T).Name}");
        }
    }

    /// <summary>What marks a failure to read the whole item as something that is not an object: the type that was wanted.</summary>
    private const string RootKey = "IsomerAce.Json.Root";

    /// <summary>
    /// The failure of a read of the whole item as a single value (a number, a list, a dictionary): what the engine
    /// reports for it is the document's, and is said so. An element of <c>ReadAll</c> says which one it was.
    /// </summary>
    protected override Exception Failed(Exception error, string what)
    {
        string whole = Description + " could not be read into ";

        if (!what.StartsWith(whole, StringComparison.Ordinal))
        {
            return base.Failed(error, what);
        }

        string target = what[whole.Length..];
        DataException failure = new($"The JSON could not be read into {target}: {error.Message}", error);
        failure.Data[RootKey] = target;
        return failure;
    }

    /// <summary>The type a failure says the whole item could not be read as; null for any other failure.</summary>
    internal static string? WholeItemOf(Exception error) => error.Data[RootKey] as string;

    private static InvalidOperationException NotAnArray(string kind)
        => new($"ReadAll reads the elements of a JSON array, and the document holds a JSON {kind}. Use Read for a single value.");

    /// <summary>
    /// The bytes in an array of the pool, without a byte order mark: a document is parsed once from memory it
    /// can keep, where one made from a span is read twice, first to find its end. What a read gives is cloned
    /// out of the document, so nothing points into the array when it goes back.
    /// </summary>
    private static byte[] Hold(ReadOnlySpan<byte> utf8, out int length)
    {
        // Parsing does not skip a byte order mark, as parsing a stream does.
        if (utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF)
        {
            utf8 = utf8[3..];
        }

        byte[] held = ArrayPool<byte>.Shared.Rent(utf8.Length);
        utf8.CopyTo(held);
        length = utf8.Length;
        return held;
    }

    private static void Release(byte[] held, int length)
    {
        held.AsSpan(0, length).Clear();
        ArrayPool<byte>.Shared.Return(held);
    }

    private IEnumerable<T> Streamed<T>(Stream utf8, Func<JsonElement, T> map)
    {
        using JsonArrayReader reader = new();
        int index = 0;

        while (true)
        {
            switch (reader.Next(out JsonDocument? document))
            {
                case JsonArrayReader.Step.Element:
                    T item;

                    using (document)
                    {
                        item = Reading(document!.RootElement, map, index);
                    }

                    index++;
                    yield return item;
                    break;

                case JsonArrayReader.Step.NeedMore:
                    Memory<byte> room = reader.Room();
                    reader.Filled(Read(utf8, room));
                    break;

                default:
                    yield break;
            }
        }
    }

    private async IAsyncEnumerable<T> StreamedAsync<T>(
        Stream utf8, Func<JsonElement, T> map, [EnumeratorCancellation] CancellationToken cancellation)
    {
        using JsonArrayReader reader = new();
        int index = 0;

        while (true)
        {
            cancellation.ThrowIfCancellationRequested();

            switch (reader.Next(out JsonDocument? document))
            {
                case JsonArrayReader.Step.Element:
                    T item;

                    using (document)
                    {
                        item = Reading(document!.RootElement, map, index);
                    }

                    index++;
                    yield return item;
                    break;

                case JsonArrayReader.Step.NeedMore:
                    reader.Filled(await utf8.ReadAsync(reader.Room(), cancellation).ConfigureAwait(false));
                    break;

                default:
                    yield break;
            }
        }
    }

    private static int Read(Stream utf8, Memory<byte> room)
    {
        System.Runtime.InteropServices.MemoryMarshal.TryGetArray(room, out ArraySegment<byte> segment);
        return utf8.Read(segment.Array!, segment.Offset, segment.Count);
    }
}
