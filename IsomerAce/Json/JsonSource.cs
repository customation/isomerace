using System.Buffers;
using System.Collections.Concurrent;
using System.Data;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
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
/// enum is its number, or its name in any case. A <c>Dictionary&lt;K, V&gt;</c>
/// (also as <c>IDictionary</c> or <c>IReadOnlyDictionary</c>) is read from a
/// JSON object, each property an entry, where its keys are strings or have a text (a number, a date, an enum), and
/// else from a JSON array of objects with a key and a value. A <see cref="JsonElement"/> or
/// <see cref="object"/> member, and a collection of them, gets elements that
/// stay usable after the document they came from is gone.
/// </para>
/// <para>
/// Registered with <see cref="Mapper.AddSource{TItem}"/>, or not: without a
/// registration of its own, <see cref="Default"/> is what reads a
/// <see cref="JsonElement"/> when one is mapped.
/// </para>
/// <para>
/// Text, bytes and streams are read through <see cref="Json.From(string, JsonSource)"/> and the other forms
/// of <c>Json.From</c>, which take the source to read with. <see cref="Read{T}(ReadOnlySpan{byte})"/> and
/// <see cref="ReadAll{T}(ReadOnlySpan{byte})"/> read bytes that are only a span, which no input can hold.
/// </para>
/// <para>
/// Text, bytes and streams are read forward, straight from a <see cref="Utf8JsonReader"/>, with no document made
/// of them: the members of an object are read as the reader meets them. A <see cref="JsonElement"/> that is
/// parsed already is read from the document. A read that fails, other than for text that is not JSON, is done
/// again from a document, so that the failure is the document's. The two give the same objects, apart from a
/// member that appears more than once in one object with a null among the repeats: a null never replaces a value
/// read earlier from the reader, where in a document the last occurrence decides and a null there means missing.
/// </para>
/// </remarks>
public sealed class JsonSource : Source<JsonElement>
{
    private readonly JsonNamingPolicy? _naming;

    /// <summary>What reads text, bytes and streams straight from the reader; made when first wanted.</summary>
    private JsonReaderSource? _reading;

    /// <summary>For each type that was asked for, the read that builds it from the reader, or null where the reader source cannot.</summary>
    private readonly ConcurrentDictionary<Type, object?> _reads = new();

    /// <summary>Reads each member from the property of its own name, else from the one in camel case.</summary>
    public JsonSource()
        : this(JsonNamingPolicy.CamelCase)
    {
    }

    /// <summary>Reads each member from the property of its own name, else from the one the policy gives.</summary>
    /// <param name="naming">How a member's name is changed to the form the JSON has; null to read the member's own name only.</param>
    public JsonSource(JsonNamingPolicy? naming)
        : this(naming, derivedTexts: true)
    {
    }

    /// <param name="naming">As that of the other constructor.</param>
    /// <param name="derivedTexts">Whether a class derived from a type that is its text is read from a JSON string.</param>
    private JsonSource(JsonNamingPolicy? naming, bool derivedTexts)
    {
        _naming = naming;

        Convert<JsonElement, bool>(static element => element.GetBoolean());
        Convert<JsonElement, int>(static element => element.GetInt32());
        Convert<JsonElement, long>(static element => element.GetInt64());
        Convert<JsonElement, double>(JsonReads.Double);
        Convert<JsonElement, decimal>(static element => element.GetDecimal());
        Convert<JsonElement, uint>(static element => element.GetUInt32());
        Convert<JsonElement, ulong>(static element => element.GetUInt64());
        Convert<JsonElement, short>(static element => element.GetInt16());
        Convert<JsonElement, ushort>(static element => element.GetUInt16());
        Convert<JsonElement, byte>(static element => element.GetByte());
        Convert<JsonElement, sbyte>(static element => element.GetSByte());
        Convert<JsonElement, float>(JsonReads.Single);
        Convert<JsonElement, string>(static element => element.GetString()!);
        Convert<JsonElement, char>(JsonReads.Character);
        Convert<JsonElement, Guid>(static element => element.GetGuid());
        Convert<JsonElement, DateTime>(static element => element.GetDateTime());
        Convert<JsonElement, DateTimeOffset>(static element => element.GetDateTimeOffset());
        Convert<JsonElement, TimeSpan>(JsonReads.Duration);
        Convert<JsonElement, byte[]>(static element => element.GetBytesFromBase64());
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
        Convert<JsonElement>(wanted => !TextTypes.IsDerived(wanted) ? JsonShapes.For(wanted) : derivedTexts ? Derived(wanted) : null);
        Convert<JsonElement>(Entries);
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

    /// <summary>What reads a class derived from a type that is its text: from a string its text, from an object the values its constructor takes. Null where it is not read from text.</summary>
    private Delegate? Derived(Type wanted)
        => JsonShapes.For(wanted) is { } read
            ? (Delegate)typeof(JsonSource).GetMethod(nameof(DerivedOf), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(wanted).Invoke(this, [read])!
            : null;

    private Func<JsonElement, T> DerivedOf<T>(Func<JsonElement, T> read)
    {
        Func<JsonElement, T>? build = null;

        return element => element.ValueKind == JsonValueKind.Object
            ? (build ??= new JsonSource(_naming, derivedTexts: false).For<T>())(element)
            : read(element);
    }

    /// <summary>
    /// The conversion of an element to the entries of a dictionary with keys that are no strings, which the engine asks for
    /// as a sequence of pairs; null for any other type.
    /// </summary>
    private Delegate? Entries(Type wanted)
        => wanted.IsGenericType && wanted.GetGenericTypeDefinition() == typeof(IEnumerable<>)
            && wanted.GenericTypeArguments[0] is { IsGenericType: true } entry && entry.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
            && entry.GenericTypeArguments is [{ } key, { } value] && value == typeof(JsonElement) && key != typeof(string)
            ? (Delegate)typeof(JsonSource).GetMethod(nameof(EntriesOf), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(key).Invoke(this, null)!
            : null;

    private Func<JsonElement, IEnumerable<KeyValuePair<TKey, JsonElement>>> EntriesOf<TKey>()
    {
        JsonKeys key = new([nameof(KeyValuePair<int, int>.Key)], _naming);
        JsonKeys value = new([nameof(KeyValuePair<int, int>.Value)], _naming);

        // The method for a key is made when an array has one: a key can be of the type that is being compiled.
        return element => element.ValueKind switch
        {
            JsonValueKind.Object when KeyTexts.Has(typeof(TKey)) => Properties(element),
            JsonValueKind.Array => Pairs(element),
            _ => throw new InvalidOperationException(
                (KeyTexts.Has(typeof(TKey)) ? "A JSON object, or a JSON array of keys and values, is wanted" : "A JSON array of keys and values is wanted")
                + $", and this is a JSON {JsonReads.KindName(element.ValueKind)}."),
        };

        IEnumerable<KeyValuePair<TKey, JsonElement>> Properties(JsonElement element)
        {
            Func<JsonElement, TKey>? read = JsonTexts.IsCallers(typeof(TKey)) ? For<TKey>() : null;

            foreach (JsonProperty property in element.EnumerateObject())
            {
                yield return new(read == null ? KeyTexts.Read<TKey>(property.Name) : NamedKey(read, property.Name), property.Value);
            }
        }

        IEnumerable<KeyValuePair<TKey, JsonElement>> Pairs(JsonElement element)
        {
            Func<JsonElement, TKey>? read = null;

            foreach (JsonElement pair in element.EnumerateArray())
            {
                if (pair.ValueKind != JsonValueKind.Object || !Property(pair, key, out JsonElement held))
                {
                    throw new KeyException($"An entry is a JSON object with a '{key.Display}', and this is {(pair.ValueKind == JsonValueKind.Object ? "one without" : $"a JSON {JsonReads.KindName(pair.ValueKind)}")}.");
                }

                yield return new(KeyOf(read ??= For<TKey>(), held), Property(pair, value, out JsonElement found) ? found : Null);
            }
        }
    }

    /// <summary>A key that is a property name, read as a JSON string with that text is: by the caller's own conversion.</summary>
    private static TKey NamedKey<TKey>(Func<JsonElement, TKey> read, string name)
    {
        using JsonDocument text = JsonDocument.Parse($"\"{JsonEncodedText.Encode(name)}\"");

        try
        {
            return read(text.RootElement);
        }
        catch (Exception error)
        {
            throw new KeyException($"The key '{name}' could not be read as {typeof(TKey).Name}: {error.Message}", error);
        }
    }

    private static TKey KeyOf<TKey>(Func<JsonElement, TKey> read, JsonElement held)
    {
        try
        {
            return read(held);
        }
        catch (Exception error) when (error is DataException or FormatException or InvalidOperationException or OverflowException)
        {
            throw new KeyException($"A key could not be read: {error.Message}", error);
        }
    }

    /// <summary>What stands for the value of an entry that has none.</summary>
    private static readonly JsonElement Null = NullElement();

    private static JsonElement NullElement()
    {
        using JsonDocument document = JsonDocument.Parse("null");
        return document.RootElement.Clone();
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

    /// <summary>One JSON document, the text of which is <paramref name="json"/>; a root that is JSON null gives <c>default</c>.</summary>
    internal T? Read<T>(string json)
    {
        if (Reads<T>() is { } read)
        {
            return ReadText(json, read);
        }

        using JsonDocument document = JsonDocument.Parse(json);
        return Root<T>(document.RootElement);
    }

    /// <summary>
    /// Maps one JSON document in UTF-8, with or without a byte order mark, that is only a span: the door for
    /// bytes no input can hold. Bytes in an array or in memory are read with
    /// <c>Mapper&lt;T&gt;.Map(Json.From(utf8, source))</c>. A root that is JSON null gives <c>default</c>.
    /// </summary>
    /// <typeparam name="T">What the root is read as: an object, a record, a single value, or a collection of them.</typeparam>
    /// <param name="utf8">The JSON.</param>
    /// <exception cref="JsonException">The bytes are not JSON.</exception>
    /// <exception cref="InvalidOperationException"><typeparamref name="T"/> cannot be built from the source.</exception>
    /// <exception cref="System.Data.DataException">A value cannot be read as the member it is for.</exception>
    public T? Read<T>(ReadOnlySpan<byte> utf8)
    {
        if (Reads<T>() is { } read)
        {
            ReadOnlySpan<byte> bytes = WithoutMark(utf8);

            try
            {
                return Whole(bytes, read);
            }
            catch (Exception error) when (error is not JsonException)
            {
                return AgainFrom<T>(bytes);
            }
        }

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

    /// <summary>One JSON document read from <paramref name="utf8"/> to its end, which is not closed; a root that is JSON null gives <c>default</c>.</summary>
    internal T? Read<T>(Stream utf8)
    {
        if (Reads<T>() is { } read)
        {
            byte[] held = Drain(utf8, out int length);

            try
            {
                ReadOnlySpan<byte> bytes = WithoutMark(held.AsSpan(0, length));

                try
                {
                    return Whole(bytes, read);
                }
                catch (Exception error) when (error is not JsonException)
                {
                    return Again<T>(held.AsMemory(length - bytes.Length, bytes.Length));
                }
            }
            finally
            {
                Release(held, length);
            }
        }

        using JsonDocument document = JsonDocument.Parse(utf8);
        return Root<T>(document.RootElement);
    }

    /// <summary>Each element of the JSON array in <paramref name="json"/>.</summary>
    internal List<T> ReadAll<T>(string json)
    {
        if (Reads<T>() is { } read)
        {
            byte[] held = Transcode(json, out int length);

            try
            {
                try
                {
                    return Elements(held.AsSpan(0, length), read);
                }
                catch (Exception error) when (error is not JsonException)
                {
                    return AgainAll<T>(held.AsMemory(0, length));
                }
            }
            finally
            {
                Release(held, length);
            }
        }

        using JsonDocument document = JsonDocument.Parse(json);
        return Elements<T>(document.RootElement);
    }

    /// <summary>
    /// Maps each element of the JSON array in <paramref name="utf8"/>, with or without a byte order mark, that
    /// is only a span: the door for bytes no input can hold. Bytes in an array or in memory are read with
    /// <c>Mapper&lt;T&gt;.MapAll(Json.From(utf8, source))</c>.
    /// </summary>
    /// <typeparam name="T">What each element is read as.</typeparam>
    /// <param name="utf8">The JSON: an array.</param>
    /// <exception cref="JsonException">The bytes are not JSON.</exception>
    /// <exception cref="InvalidOperationException">The root is not an array, or <typeparamref name="T"/> cannot be built from the source.</exception>
    /// <exception cref="System.Data.DataException">A value cannot be read as the member it is for.</exception>
    public List<T> ReadAll<T>(ReadOnlySpan<byte> utf8)
    {
        if (Reads<T>() is { } read)
        {
            ReadOnlySpan<byte> bytes = WithoutMark(utf8);

            try
            {
                return Elements(bytes, read);
            }
            catch (Exception error) when (error is not JsonException)
            {
                return AgainAllFrom<T>(bytes);
            }
        }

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

    /// <summary>Each element of the JSON array read from <paramref name="utf8"/> to its end, which is not closed.</summary>
    internal List<T> ReadAll<T>(Stream utf8) => AllOf<T>(Drain(utf8, out int length), length);

    /// <summary>As <see cref="ReadAll{T}(Stream)"/>, reading the stream without blocking.</summary>
    internal async Task<List<T>> ReadAllAsync<T>(Stream utf8, CancellationToken cancellation)
    {
        (byte[] held, int length) = await DrainAsync(utf8, cancellation).ConfigureAwait(false);
        return AllOf<T>(held, length);
    }

    /// <summary>
    /// Each element of the JSON array in <paramref name="utf8"/>, one at a time as the stream is read: the
    /// stream is read in blocks, an element is mapped and handed out as soon as it is whole, and nothing but
    /// the bytes not yet used is kept, so a stream of any length needs the memory of its largest element. The
    /// method that maps is compiled when this is called; the stream is read when the result is enumerated, and
    /// is not closed. A failure in the JSON, or in an element, comes when that element is reached, after the
    /// elements before it.
    /// </summary>
    internal IEnumerable<T> Stream<T>(Stream utf8) => Reads<T>() is { } read ? Streamed(utf8, read) : Streamed(utf8, For<T>());

    /// <summary>As <see cref="Stream{T}(System.IO.Stream)"/>, reading the stream without blocking.</summary>
    internal IAsyncEnumerable<T> StreamAsync<T>(Stream utf8, CancellationToken cancellation)
        => Reads<T>() is { } read ? StreamedAsync(utf8, read, cancellation) : StreamedAsync(utf8, For<T>(), cancellation);

    /// <summary>The text as UTF-8 that a stream can be read from, for elements handed out one at a time.</summary>
    internal static MemoryStream Utf8Of(string json)
    {
        byte[] held = Transcode(json, out int length);
        byte[] bytes = held.AsSpan(0, length).ToArray();
        Release(held, length);
        return new MemoryStream(bytes, writable: false);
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
    internal const string RootKey = "IsomerAce.Json.Root";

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
        => new($"MapAll and Stream read the elements of a JSON array, and the document holds a JSON {kind}. Use Map for a single value.");

    /// <summary>
    /// The bytes in an array of the pool, without a byte order mark: a document is parsed once from memory it
    /// can keep, where one made from a span is read twice, first to find its end. What a read gives is cloned
    /// out of the document, so nothing points into the array when it goes back.
    /// </summary>
    private static byte[] Hold(ReadOnlySpan<byte> utf8, out int length)
    {
        utf8 = WithoutMark(utf8);

        byte[] held = ArrayPool<byte>.Shared.Rent(utf8.Length);
        utf8.CopyTo(held);
        length = utf8.Length;
        return held;
    }

    /// <summary><see cref="Again{T}"/> for bytes the caller owns, which are copied to where a document can keep them.</summary>
    private T? AgainFrom<T>(ReadOnlySpan<byte> utf8)
    {
        byte[] held = ArrayPool<byte>.Shared.Rent(utf8.Length);
        utf8.CopyTo(held);

        try
        {
            return Again<T>(held.AsMemory(0, utf8.Length));
        }
        finally
        {
            Release(held, utf8.Length);
        }
    }

    /// <summary><see cref="AgainAll{T}"/> for bytes the caller owns, which are copied to where a document can keep them.</summary>
    private List<T> AgainAllFrom<T>(ReadOnlySpan<byte> utf8)
    {
        byte[] held = ArrayPool<byte>.Shared.Rent(utf8.Length);
        utf8.CopyTo(held);

        try
        {
            return AgainAll<T>(held.AsMemory(0, utf8.Length));
        }
        finally
        {
            Release(held, utf8.Length);
        }
    }

    private static void Release(byte[] held, int length)
    {
        held.AsSpan(0, length).Clear();
        ArrayPool<byte>.Shared.Return(held);
    }

    /// <summary>The bytes without a byte order mark: parsing does not skip one, as parsing a stream does.</summary>
    private static ReadOnlySpan<byte> WithoutMark(ReadOnlySpan<byte> utf8)
        => utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF ? utf8[3..] : utf8;

    /// <summary>The read that builds <typeparamref name="T"/> from the reader; null where the reader source cannot, and the elements are read from parsed documents.</summary>
    private JsonRead<T>? Reads<T>()
    {
        if (_reads.TryGetValue(typeof(T), out object? known))
        {
            return (JsonRead<T>?)known;
        }

        JsonReaderSource source = LazyInitializer.EnsureInitialized(ref _reading, () => new JsonReaderSource(_naming))!;
        JsonRead<T>? read = source.TryFor(out JsonRead<T>? made) ? made : null;
        _reads[typeof(T)] = read;
        return read;
    }

    /// <summary>UTF-8 that refuses half of a surrogate pair, as parsing a string does, instead of making a replacement character of it.</summary>
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The text as UTF-8 in an array of the pool; no byte order mark is made into one.</summary>
    private static byte[] Transcode(string json, out int length)
    {
        try
        {
            length = Strict.GetByteCount(json);
        }
        catch (EncoderFallbackException error)
        {
            throw new ArgumentException("Cannot transcode invalid UTF-16 string to UTF-8 JSON text.", error);
        }

        byte[] held = ArrayPool<byte>.Shared.Rent(length);
        Strict.GetBytes(json, 0, json.Length, held, 0);
        return held;
    }

    /// <summary>The elements of the array in <paramref name="held"/>, an array of the pool that goes back when they are read.</summary>
    private List<T> AllOf<T>(byte[] held, int length)
    {
        try
        {
            ReadOnlySpan<byte> bytes = WithoutMark(held.AsSpan(0, length));

            if (Reads<T>() is { } read)
            {
                try
                {
                    return Elements(bytes, read);
                }
                catch (Exception error) when (error is not JsonException)
                {
                    return AgainAll<T>(held.AsMemory(length - bytes.Length, bytes.Length));
                }
            }

            using JsonDocument document = JsonDocument.Parse(held.AsMemory(length - bytes.Length, bytes.Length));
            return Elements<T>(document.RootElement);
        }
        finally
        {
            Release(held, length);
        }
    }

    /// <summary>As <see cref="Drain"/>, reading without blocking.</summary>
    private static async Task<(byte[] Held, int Length)> DrainAsync(Stream utf8, CancellationToken cancellation)
    {
        byte[] held = ArrayPool<byte>.Shared.Rent(16 * 1024);
        int length = 0;

        try
        {
            while (true)
            {
                if (length == held.Length)
                {
                    byte[] larger = ArrayPool<byte>.Shared.Rent(held.Length * 2);
                    Buffer.BlockCopy(held, 0, larger, 0, length);
                    Release(held, length);
                    held = larger;
                }

                int read = await utf8.ReadAsync(held.AsMemory(length), cancellation).ConfigureAwait(false);

                if (read == 0)
                {
                    return (held, length);
                }

                length += read;
            }
        }
        catch
        {
            Release(held, length);
            throw;
        }
    }

    /// <summary>What the stream holds to its end, in an array of the pool.</summary>
    private static byte[] Drain(Stream utf8, out int length)
    {
        byte[] held = ArrayPool<byte>.Shared.Rent(16 * 1024);
        length = 0;

        while (true)
        {
            if (length == held.Length)
            {
                byte[] larger = ArrayPool<byte>.Shared.Rent(held.Length * 2);
                Buffer.BlockCopy(held, 0, larger, 0, length);
                Release(held, length);
                held = larger;
            }

            int read = utf8.Read(held, length, held.Length - length);

            if (read == 0)
            {
                return held;
            }

            length += read;
        }
    }

    private T? ReadText<T>(string json, JsonRead<T> read)
    {
        byte[] held = Transcode(json, out int length);

        try
        {
            try
            {
                return Whole(held.AsSpan(0, length), read);
            }
            catch (Exception error) when (error is not JsonException)
            {
                return Again<T>(held.AsMemory(0, length));
            }
        }
        finally
        {
            Release(held, length);
        }
    }

    /// <summary>
    /// The bytes read again from a parsed document, as a read that has no reader to go forward with reads them: what a
    /// read from the reader could not finish is finished here, so that a failure says what the document's read says.
    /// </summary>
    private T? Again<T>(ReadOnlyMemory<byte> utf8)
    {
        using JsonDocument document = JsonDocument.Parse(utf8);
        return Root<T>(document.RootElement);
    }

    /// <summary>The elements of the array the bytes hold, read again from a parsed document as <see cref="Again{T}"/> does.</summary>
    private List<T> AgainAll<T>(ReadOnlyMemory<byte> utf8)
    {
        using JsonDocument document = JsonDocument.Parse(utf8);
        return Elements<T>(document.RootElement);
    }

    /// <summary>One value, which is all that the bytes hold; JSON null is <c>default</c>.</summary>
    private T? Whole<T>(ReadOnlySpan<byte> utf8, JsonRead<T> read)
    {
        Utf8JsonReader reader = new(utf8, isFinalBlock: true, state: default);
        reader.Read();
        T? value;

        if (reader.TokenType == JsonTokenType.Null)
        {
            value = default;
        }
        else
        {
            value = ReadElement(ref reader, read, -1);
        }

        // Only white space may follow the value: the reader throws for anything else.
        if (reader.Read())
        {
            throw new JsonException("The JSON holds more than one value.");
        }

        return value;
    }

    /// <summary>The elements of the array the bytes hold.</summary>
    private List<T> Elements<T>(ReadOnlySpan<byte> utf8, JsonRead<T> read)
    {
        Utf8JsonReader reader = new(utf8, isFinalBlock: true, state: default);
        reader.Read();

        if (reader.TokenType != JsonTokenType.StartArray)
        {
            throw NotAnArray(JsonReaderReads.KindName(reader.TokenType));
        }

        List<T> items = [];

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            items.Add(ReadElement(ref reader, read, items.Count));
        }

        if (reader.Read())
        {
            throw new JsonException("The JSON holds more than one value.");
        }

        return items;
    }

    /// <summary>
    /// Reads one element, the root (<paramref name="index"/> below 0) or an element of the root array, as
    /// <see cref="Reading"/> does: what the source's own methods report passes as it is; a failure of the JSON itself too;
    /// any other failure of the read is reported as one.
    /// </summary>
    private T ReadElement<T>(ref Utf8JsonReader reader, JsonRead<T> read, int index)
    {
        try
        {
            return read(ref reader);
        }
        catch (DataException failure) when (index >= 0 && JsonReaderSource.WholeTarget(failure, typeof(T)) is not null)
        {
            string target = JsonReaderSource.WholeTarget(failure, typeof(T))!;
            throw Failed(failure.InnerException!, $"Element {index} of the JSON array could not be read into {target}");
        }
        catch (DataException failure) when (index < 0 && JsonReaderSource.WholeTarget(failure, typeof(T)) is not null)
        {
            string target = JsonReaderSource.WholeTarget(failure, typeof(T))!;
            DataException whole = new($"The JSON could not be read into {target}: {failure.InnerException!.Message}", failure.InnerException);
            whole.Data[RootKey] = target;
            throw whole;
        }
        catch (Exception error) when (error is not DataException and not JsonException)
        {
            throw Failed(
                error,
                index < 0
                    ? $"The JSON could not be read into {typeof(T).Name}"
                    : $"Element {index} of the JSON array could not be read into {typeof(T).Name}");
        }
    }

    /// <summary>The element the array reader holds, read as <see cref="ReadElement"/> does.</summary>
    private T ReadHeld<T>(JsonArrayReader elements, JsonRead<T> read, int index)
    {
        try
        {
            Utf8JsonReader reader = elements.Element();
            return ReadElement(ref reader, read, index);
        }
        catch (Exception error) when (error is not JsonException)
        {
            // The element is read again from a document made of its bytes, which are still where the reader found them.
            using JsonDocument document = JsonDocument.Parse(elements.Held());
            return Reading(document.RootElement, For<T>(), index);
        }
    }

    private IEnumerable<T> Streamed<T>(Stream utf8, JsonRead<T> read)
    {
        using JsonArrayReader reader = new();
        int index = 0;

        while (true)
        {
            switch (reader.Next())
            {
                case JsonArrayReader.Step.Element:
                    T item = ReadHeld(reader, read, index);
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
        Stream utf8, JsonRead<T> read, [EnumeratorCancellation] CancellationToken cancellation)
    {
        using JsonArrayReader reader = new();
        int index = 0;

        while (true)
        {
            cancellation.ThrowIfCancellationRequested();

            switch (reader.Next())
            {
                case JsonArrayReader.Step.Element:
                    T item = ReadHeld(reader, read, index);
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
