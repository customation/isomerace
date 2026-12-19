using System.Data;
using System.Numerics;
using System.Reflection;
using System.Text.Json;

namespace IsomerAce.Json;

/// <summary>
/// JSON read straight from a <see cref="Utf8JsonReader"/>, by the engine's reader sources: the
/// values of an object are read as the reader meets them, each into a local, and the object is built
/// when it is over. What <see cref="JsonSource"/> reads from text, bytes and streams goes through here
/// where it can; what it reads from an element that is parsed already does not.
/// </summary>
/// <remarks>
/// The names a member is read from are the ones <see cref="JsonSource"/> looks for, in the same order of
/// preference: the name <c>[JsonPropertyName]</c> gives, exactly; else the member's own name, then
/// as the naming policy gives it. The reads and their results are those of <see cref="JsonSource"/>.
/// </remarks>
internal sealed class JsonReaderSource : ReaderSource
{
    /// <summary>What marks a failure of a read of the whole JSON: its value is "value" for a single value, else "list" for a type that may be a collection.</summary>
    private const string WholeKey = "IsomerAce.Json.Whole";

    private const string TargetKey = "IsomerAce.Json.Target";

    private const string ValueWords = "The value could not be read into ";

    private const string ExactMark = "\u0001";

    private static readonly MethodInfo EnumerationMethod = typeof(JsonReaderReads).GetMethod(nameof(JsonReaderReads.Enumeration))!;

    private static readonly Dictionary<Type, Delegate> Numbers = new()
    {
        [typeof(IntPtr)] = new JsonRead<IntPtr>(JsonReaderReads.Pointer),
        [typeof(UIntPtr)] = new JsonRead<UIntPtr>(JsonReaderReads.UnsignedPointer),
        [typeof(BigInteger)] = new JsonRead<BigInteger>(JsonReaderReads.Big),
#if NET
        [typeof(Half)] = new JsonRead<Half>(JsonReaderReads.Half),
        [typeof(Int128)] = new JsonRead<Int128>(JsonReaderReads.Wide),
        [typeof(UInt128)] = new JsonRead<UInt128>(JsonReaderReads.UnsignedWide),
#endif
    };

    private readonly JsonNamingPolicy? _naming;

    /// <summary>A reader source whose members are read under their own name, else as <paramref name="naming"/> gives it.</summary>
    /// <param name="naming">How a member's name is changed to the form the JSON has; null to read the member's own name only.</param>
    public JsonReaderSource(JsonNamingPolicy? naming)
        : base(typeof(JsonRead<>))
    {
        _naming = naming;

        Value(new JsonRead<bool>(JsonReaderReads.Boolean));
        Value(new JsonRead<int>(JsonReaderReads.Int32));
        Value(new JsonRead<long>(JsonReaderReads.Int64));
        Value(new JsonRead<double>(JsonReaderReads.Double));
        Value(new JsonRead<decimal>(JsonReaderReads.Decimal));
        Value(new JsonRead<uint>(JsonReaderReads.UInt32));
        Value(new JsonRead<ulong>(JsonReaderReads.UInt64));
        Value(new JsonRead<short>(JsonReaderReads.Int16));
        Value(new JsonRead<ushort>(JsonReaderReads.UInt16));
        Value(new JsonRead<byte>(JsonReaderReads.Byte));
        Value(new JsonRead<sbyte>(JsonReaderReads.SByte));
        Value(new JsonRead<float>(JsonReaderReads.Single));
        Value(new JsonRead<string>(JsonReaderReads.String));
        Value(new JsonRead<char>(JsonReaderReads.Character));
        Value(new JsonRead<Guid>(JsonReaderReads.Guid));
        Value(new JsonRead<DateTime>(JsonReaderReads.DateTime));
        Value(new JsonRead<DateTimeOffset>(JsonReaderReads.DateTimeOffset));
        Value(new JsonRead<TimeSpan>(JsonReaderReads.Duration));
        Value(new JsonRead<byte[]>(JsonReaderReads.Bytes));
        Value(new JsonRead<Uri>(JsonReaderReads.Address));
        Value(new JsonRead<Version>(JsonReaderReads.Release));
#if NET
        Value(new JsonRead<DateOnly>(JsonReaderReads.Date));
        Value(new JsonRead<TimeOnly>(JsonReaderReads.Time));
#endif

        // What is kept of the text is a copy of the part that is the value.
        Value(new JsonRead<JsonElement>(JsonReaderReads.Element));
        Value(new JsonRead<object>(JsonReaderReads.ElementAsObject));
        Value(Open);

        Null(new JsonIsNull(JsonReaderReads.IsNull));
        Skip(new JsonSkip(JsonReaderReads.Skip));
        Members(new JsonBegin(JsonReaderReads.BeginObject), new JsonNextMember(JsonReaderReads.NextMember));
        Items(new JsonBegin(JsonReaderReads.BeginArray), new JsonNextItem(JsonReaderReads.NextItem));
        Entries(new JsonBegin(JsonReaderReads.BeginObject), new JsonNextEntry(JsonReaderReads.NextEntry));
    }

    /// <summary>The properties of the JSON object.</summary>
    public override string Description => "the properties of the JSON object";

    /// <summary>
    /// Whether <paramref name="type"/> is what a collection is read as, and may be given a JSON array or
    /// object as a whole: what a failure of the whole read is worded for.
    /// </summary>
    /// <param name="type">The type that is read.</param>
    public static bool IsCollection(Type type)
    {
        if (type.IsArray)
        {
            return true;
        }

        if (!type.IsGenericType)
        {
            return false;
        }

        Type definition = type.GetGenericTypeDefinition();

        return definition == typeof(List<>)
            || definition == typeof(HashSet<>)
            || definition == typeof(Dictionary<,>)
            || definition == typeof(IList<>)
            || definition == typeof(ICollection<>)
            || definition == typeof(IEnumerable<>)
            || definition == typeof(IReadOnlyList<>)
            || definition == typeof(IReadOnlyCollection<>)
            || definition == typeof(ISet<>)
            || definition == typeof(IDictionary<,>)
            || definition == typeof(IReadOnlyDictionary<,>)
#if NET
            || definition == typeof(IReadOnlySet<>)
#endif
            ;
    }

    /// <summary>
    /// What a failure of reading the whole of the JSON as <paramref name="target"/> calls the type, as
    /// <see cref="JsonSource"/> calls it for a parsed document; null for a failure that is not one of the whole.
    /// </summary>
    /// <param name="failure">What was thrown.</param>
    /// <param name="target">The type that was read.</param>
    public static string? WholeTarget(DataException failure, Type target)
        => failure.InnerException == null
            ? null
            : failure.Data[WholeKey] switch
            {
                "value" => failure.Data[TargetKey] as string,
                "list" when IsCollection(target) => target.Name,
                _ => null,
            };

    /// <summary>
    /// A failure of the format of the JSON is thrown as it is, wherever in the text it was met, and any other as the
    /// engine words it. The engine wraps a failure in an element or an entry of a collection with the place of it, and
    /// the format failure is found inside that.
    /// </summary>
    protected override Exception Failed(Exception error, string what)
    {
        for (Exception? current = error; current != null; current = current.InnerException)
        {
            if (current is JsonException)
            {
                return current;
            }
        }

        DataException failure = new($"{what}: {error.Message}", error);

        if (what.StartsWith(ValueWords, StringComparison.Ordinal))
        {
            failure.Data[WholeKey] = "value";
            failure.Data[TargetKey] = what[ValueWords.Length..];
        }
        else if (what.EndsWith(" could not be read", StringComparison.Ordinal))
        {
            failure.Data[WholeKey] = "list";
        }

        return failure;
    }

    /// <summary>Names the UTF-8 form of the names, for the reader to find them by.</summary>
    protected override object Lookup(IReadOnlyList<string> names)
    {
        string[] texts = new string[names.Count];

        for (int i = 0; i < texts.Length; i++)
        {
            texts[i] = IsExact(names[i]) ? names[i][1..] : names[i];
        }

        return new JsonNames(texts);
    }

    /// <summary>The member as the property it is named by, as the naming policy gives it unless the name is exact.</summary>
    protected override string Describe(string name)
        => name.Length == 0
            ? "The value"
            : $"Property '{(IsExact(name) ? name[1..] : _naming?.ConvertName(name) ?? name)}'";

    /// <summary>Whether the member is read: not one that <c>[JsonIgnore]</c> leaves out.</summary>
    protected override bool Includes(MemberInfo member) => !JsonAttributes.Ignored(member, reading: true);

    /// <summary>
    /// The names the member is found under, best first: the one <c>[JsonPropertyName]</c> gives, exactly, then
    /// each other name as it is and as the naming policy gives it.
    /// </summary>
    protected override IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names)
    {
        List<string> given = [];

        if (JsonAttributes.Name(member) is { } exact)
        {
            given.Add(ExactMark + exact);
            names = [.. names.Where(name => name != member.Name)];
        }

        foreach (string name in names)
        {
            Add(given, name);

            if (_naming != null)
            {
                Add(given, _naming.ConvertName(name));
            }
        }

        return given;
    }

    private static bool IsExact(string name) => name.StartsWith(ExactMark, StringComparison.Ordinal);

    private static void Add(List<string> texts, string text)
    {
        if (!texts.Contains(text))
        {
            texts.Add(text);
        }
    }

    private static Delegate? Open(Type wanted)
    {
        if (Numbers.TryGetValue(wanted, out Delegate? number))
        {
            return number;
        }

        return wanted.IsEnum
            ? EnumerationMethod.MakeGenericMethod(wanted).CreateDelegate(typeof(JsonRead<>).MakeGenericType(wanted))
            : null;
    }
}
