using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

/// <summary>
/// What the JSON source and target do through the hooks of the public API: a JSON null and a value that is
/// no object are the source's to say, an enum written by name is what <see cref="JsonStringEnumConverter"/> writes,
/// and the number types the writer has no method for are written as <see cref="JsonSerializer"/> writes them.
/// </summary>
public sealed class JsonOnTheAdditionsTests
{
    private static readonly JsonSerializerOptions EnumNames = new() { Converters = { new JsonStringEnumConverter() } };

    public enum Color
    {
        Red,
        Green = 5,
    }

    [Flags]
    public enum Rights
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    public enum Signed
    {
        Low = -3,
        High = 3,
    }

    public enum Wide : long
    {
        Small = 1,
        Large = 5_000_000_000,
    }

    public enum Narrow : byte
    {
        Low = 1,
    }

    public enum Unsigned : ulong
    {
        Top = ulong.MaxValue,
    }

    public sealed class Enums
    {
        public Color Color { get; set; }

        public Rights Rights { get; set; }

        public Signed Signed { get; set; }

        public Wide Wide { get; set; }

        public Narrow Narrow { get; set; }

        public Unsigned Unsigned { get; set; }

        public Color? Maybe { get; set; }

        public List<Rights> List { get; set; } = [];

        public Dictionary<string, Color> Map { get; set; } = [];
    }

    public sealed class Rec
    {
        public int Id { get; set; }
    }

    public sealed class Holder
    {
        public Rec? Rec { get; set; }

        public List<Rec> Recs { get; set; } = [];

        public Rec[] Array { get; set; } = [];

        public HashSet<Rec> Set { get; set; } = [];

        public Dictionary<string, Rec>? Map { get; set; }
    }

    public readonly struct Pt
    {
        public int X { get; init; }
    }

    public sealed class Points
    {
        public Pt? Maybe { get; set; }

        public List<Pt?> Many { get; set; } = [];
    }

#if NET
    public sealed class Rare
    {
        public Half Half { get; set; }

        public Int128 Wide { get; set; }

        public UInt128 UnsignedWide { get; set; }

        public Half? MaybeHalf { get; set; }

        public List<Half> Halves { get; set; } = [];

        public Dictionary<string, Int128> Wides { get; set; } = [];
    }
#endif

    private static DataException Failure(Action read) => Assert.Throws<DataException>(read);

    [Fact]
    public void ANullElementOfACollectionOfObjectsIsNull()
    {
        List<Rec?> list = Mapper<List<Rec?>>.Map(Json.From("""[null,{"id":1}]"""))!;
        Rec?[] array = Mapper<Rec?[]>.Map(Json.From("""[{"id":2},null]"""))!;
        HashSet<Rec?> set = Mapper<HashSet<Rec?>>.Map(Json.From("""[null,{"id":3}]"""))!;
        Holder holder = Mapper<Holder>.Map(Json.From("""{"recs":[null,{"id":4}],"array":[null],"set":[null],"map":{"a":null,"b":{"id":5}}}"""))!;

        Assert.Null(list[0]);
        Assert.Equal(1, list[1]!.Id);
        Assert.Equal(2, array[0]!.Id);
        Assert.Null(array[1]);
        Assert.Contains(null!, set);
        Assert.Null(holder.Recs[0]);
        Assert.Equal(4, holder.Recs[1].Id);
        Assert.Null(holder.Array[0]);
        Assert.Contains(null!, holder.Set);
        Assert.Null(holder.Map!["a"]);
        Assert.Equal(5, holder.Map["b"].Id);
    }

    [Fact]
    public void AJsonNullIsNullWhereTheTypeHasOneAndAMemberIsLeftAsItWas()
    {
        Points points = Mapper<Points>.Map(Json.From("""{"maybe":null,"many":[null,{"x":2}]}"""))!;

        Assert.Null(points.Maybe);
        Assert.Null(points.Many[0]);
        Assert.Equal(2, points.Many[1]!.Value.X);
        Assert.Null(Mapper<Rec>.Map(Json.From("null")));
        Assert.Null(Mapper<Rec?>.MapAll(Json.From("[null]"))[0]);
    }

    [Fact]
    public void AValueThatIsNoObjectIsRefusedInTheWordsOfTheSourceAndNamedOnce()
    {
        Assert.Equal("Rec could not be read: A JSON object is wanted, and this is a JSON number.", Failure(() => Mapper<Rec>.Map(Json.From("5"))).Message);
        Assert.Equal("Rec could not be read: A JSON object is wanted, and this is a JSON array.", Failure(() => Mapper<Rec>.MapAll(Json.From("[[1]]"))).Message);
        Assert.Equal(
            "Property 'rec' could not be read into Holder.Rec (Rec): A JSON object is wanted, and this is a JSON number.",
            Failure(() => Mapper<Holder>.Map(Json.From("""{"rec":5}"""))).Message);
        Assert.Equal(
            "Property 'recs' could not be read into Holder.Recs (List`1): The element at index 1 could not be read as Rec: A JSON object is wanted, and this is a JSON string.",
            Failure(() => Mapper<Holder>.Map(Json.From("""{"recs":[{"id":1},"x"]}"""))).Message);
        Assert.Equal(
            "Property 'array' could not be read into Holder.Array (Rec[]): The element at index 0 could not be read as Rec: A JSON object is wanted, and this is a JSON boolean.",
            Failure(() => Mapper<Holder>.Map(Json.From("""{"array":[true]}"""))).Message);
    }

    [Fact]
    public void AStructThatIsRefusedIsNotReadAsAnEmptyOne()
    {
        Assert.Equal(
            "Pt could not be read: A JSON object is wanted, and this is a JSON number.",
            Failure(() => Mapper<Pt>.Map(Json.From("5"))).Message);
        Assert.Equal(
            "Property 'maybe' could not be read into Points.Maybe (Nullable`1): A JSON object is wanted, and this is a JSON string.",
            Failure(() => Mapper<Points>.Map(Json.From("""{"maybe":"x"}"""))).Message);
    }

    [Fact]
    public void AnItemThatIsNoObjectIsRefusedByMapAsWell()
    {
        using JsonDocument document = JsonDocument.Parse("[1]");

        Assert.Equal(
            "Rec could not be read: A JSON object is wanted, and this is a JSON array.",
            Failure(() => Mapper<Rec>.Map(JsonSource.Default.Item(document.RootElement))).Message);
        Assert.Equal(
            "Rec could not be read: A JSON object is wanted, and this is a JSON number.",
            Failure(() => Mapper<Rec>.MapAll(JsonSource.Default.Items(document.RootElement.EnumerateArray())).ToList()).Message);
    }

    [Fact]
    public void ARefusedItemIsNotReadFrom()
    {
        // Without the refusal the first property read of a number would throw its own failure, not the source's.
        DataException failure = Failure(() => Mapper<Holder>.Map(Json.From("""{"recs":[5]}""")));

        Assert.DoesNotContain("The requested operation", failure.Message);
    }

    [Fact]
    public void AnArrayWhereAnObjectOrAnObjectWhereAnArrayIsWantedIsRefused()
    {
        Assert.Equal(
            "Property 'recs' could not be read into Holder.Recs (List`1): A JSON array is wanted, and this is a JSON object.",
            Failure(() => Mapper<Holder>.Map(Json.From("""{"recs":{"id":1}}"""))).Message);
        Assert.Equal(
            "Property 'map' could not be read into Holder.Map (Dictionary`2): A JSON object is wanted, and this is a JSON array.",
            Failure(() => Mapper<Holder>.Map(Json.From("""{"map":[]}"""))).Message);
    }

    [Fact]
    public void ElementsOfAnArrayReadAsASequenceOutliveTheirDocument()
    {
        Dictionary<string, IEnumerable<JsonElement>> entries = Mapper<Dictionary<string, IEnumerable<JsonElement>>>.Map(Json.From("""{"a":[{"x":1},{"x":2}],"b":[]}"""))!;
        List<IEnumerable<JsonElement>> nested = Mapper<List<IEnumerable<JsonElement>>>.Map(Json.From("""[[1,2],[3]]"""))!;

        GC.Collect();

        Assert.Equal([1, 2], entries["a"].Select(element => element.GetProperty("x").GetInt32()));
        Assert.Equal([1, 2], entries["a"].Select(element => element.GetProperty("x").GetInt32()));
        Assert.Empty(entries["b"]);
        Assert.Equal(2, nested.Count);
    }

    [Fact]
    public void AnElementOfTheWrongKindIsNotAnArray()
    {
        Assert.Equal(
            "The JSON could not be read into IEnumerable`1: A JSON array is wanted, and this is a JSON object.",
            Failure(() => Mapper<IEnumerable<JsonElement>>.Map(Json.From("""{"a":1}"""))).Message);
        Assert.StartsWith(
            "Property 'e' could not be read into ",
            Failure(() => Mapper<Views>.Map(Json.From("""{"e":5}"""))).Message);
    }

    public sealed class Views
    {
        public IEnumerable<JsonElement>? E { get; set; }
    }

    /// <summary>The minus of many cultures is no hyphen, and the number of a value without a name is formatted in the thread's.</summary>
    [Theory]
    [InlineData("nb-NO")]
    [InlineData("ar-SA")]
    [InlineData("en-US")]
    public void AnEnumWithoutANameIsItsNumberInEveryCulture(string culture)
    {
        System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentCulture;

        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(culture) { NumberFormat = { NegativeSign = culture == "en-US" ? "-" : "\u2212" } };
            Assert.Equal("-9", Mapper.Write((Signed)(-9), Json.ToText(new Writing(null, enumNames: true))));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void AnEnumWrittenByNameIsWhatTheEnumConverterWrites()
    {
        Writing names = new(null, enumNames: true);
        Enums[] models =
        [
            new(),
            new()
            {
                Color = Color.Green,
                Rights = Rights.Read | Rights.Write,
                Signed = Signed.Low,
                Wide = Wide.Large,
                Narrow = Narrow.Low,
                Unsigned = Unsigned.Top,
                Maybe = Color.Red,
                List = [Rights.None, Rights.Write],
                Map = new Dictionary<string, Color> { ["k"] = Color.Green },
            },
            new()
            {
                Color = (Color)99,
                Rights = (Rights)8,
                Signed = (Signed)(-9),
                Wide = (Wide)7,
                Narrow = (Narrow)250,
                Unsigned = (Unsigned)5,
                Maybe = (Color)(-1),
                List = [(Rights)1 | (Rights)8, (Rights)12, 0],
                Map = new Dictionary<string, Color> { ["k"] = (Color)42 },
            },
        ];

        foreach (Enums model in models)
        {
            Assert.Equal(JsonSerializer.Serialize(model, EnumNames), Mapper.Write(model, Json.ToText(names)));
        }

        Assert.Equal(JsonSerializer.Serialize((Color)99, EnumNames), Mapper.Write((Color)99, Json.ToText(names)));
        Assert.Equal(JsonSerializer.Serialize(Rights.Read | Rights.Write, EnumNames), Mapper.Write(Rights.Read | Rights.Write, Json.ToText(names)));
        Assert.Equal(JsonSerializer.Serialize(new[] { (Rights)9, Rights.Write }, EnumNames), Mapper.Write(new[] { (Rights)9, Rights.Write }, Json.ToText(names)));
        Assert.Equal(JsonSerializer.Serialize(new Color?[] { null, (Color)3 }, EnumNames), Mapper.Write(new Color?[] { null, (Color)3 }, Json.ToText(names)));
        Assert.Equal("""{"Color":99}""", Mapper.Write(new { Color = (Color)99 }, Json.ToText(names)));
    }

    [Fact]
    public void AnEnumWrittenByNameIsReadBack()
    {
        Writing names = new(null, enumNames: true);
        Enums model = new() { Color = Color.Green, Rights = Rights.Read | Rights.Write, Signed = Signed.Low, List = [Rights.Write] };

        Enums back = Mapper<Enums>.Map(Json.From(Mapper.Write(model, Json.ToText(names))))!;

        Assert.Equal(model.Color, back.Color);
        Assert.Equal(model.Rights, back.Rights);
        Assert.Equal(model.Signed, back.Signed);
        Assert.Equal(model.List, back.List);
    }

    [Fact]
    public void ANullEntryOfADictionaryIsWrittenAsTheSerializerWritesItWhateverTheTargetOmits()
    {
        JsonSerializerOptions whenWritingNull = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
        Writing omit = new(null, omitNulls: true);
        Dictionary<string, object?> model = new() { ["a"] = null, ["b"] = new Dictionary<string, string?> { ["c"] = null }, ["d"] = new[] { 1 } };

        Assert.Equal(JsonSerializer.Serialize(model, whenWritingNull), Mapper.Write(model, Json.ToText(omit)));
    }

    [Fact]
    public async Task AnAsyncSequenceOfATypeThatCannotBeWrittenFailsBeforeAnythingIsWritten()
    {
        using MemoryStream stream = new();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper.WriteAllAsync(Items(new DataTable()), Json.To(stream)));

        Assert.Equal(0, stream.Length);
    }

    [Fact]
    public async Task AnAsyncSequenceOfATypeThatSaysWhatItHoldsIsEmptyAsAnArrayAndOneOfObjectsWaitsForTheFirstItem()
    {
        using MemoryStream empty = new();
        using MemoryStream objects = new();

        await Mapper.WriteAllAsync(Items<Rec>(), Json.To(empty));
        await Mapper.WriteAllAsync(Items<object>(new Rec { Id = 1 }, new Holder()), Json.To(objects));

        Assert.Equal("[]", System.Text.Encoding.UTF8.GetString(empty.ToArray()));
        Assert.Equal("""[{"Id":1},{"Rec":null,"Recs":[],"Array":[],"Set":[],"Map":null}]""", System.Text.Encoding.UTF8.GetString(objects.ToArray()));
    }

    private static async IAsyncEnumerable<T> Items<T>(params T[] items)
    {
        foreach (T item in items)
        {
            await Task.Yield();
            yield return item;
        }
    }

#if NET
    [Fact]
    public void TheHalfAndTheWideIntegersAreWrittenAsTheSerializerWritesThem()
    {
        Rare[] models =
        [
            new(),
            new()
            {
                Half = (Half)1.5,
                Wide = Int128.MinValue,
                UnsignedWide = UInt128.MaxValue,
                MaybeHalf = Half.MaxValue,
                Halves = [(Half)0.1, Half.Epsilon, (Half)(-2), (Half)0],
                Wides = new Dictionary<string, Int128> { ["a"] = Int128.MaxValue, ["b"] = -5 },
            },
        ];

        foreach (Rare model in models)
        {
            Assert.Equal(JsonSerializer.Serialize(model), Mapper.Write(model, Json.ToText(Writing.Default)));
            Assert.Equal(JsonSerializer.Serialize(model, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Mapper.Write(model, Json.ToText(Writing.Web)));
        }

        Assert.Equal(JsonSerializer.Serialize((Half)2.25), Mapper.Write((Half)2.25, Json.ToText()));
        Assert.Equal(JsonSerializer.Serialize(Int128.MaxValue), Mapper.Write(Int128.MaxValue, Json.ToText()));
        Assert.Equal(JsonSerializer.Serialize(UInt128.MaxValue), Mapper.Write(UInt128.MaxValue, Json.ToText()));
        Assert.Equal(JsonSerializer.Serialize(new Half?[] { null, (Half)1 }), Mapper.Write(new Half?[] { null, (Half)1 }, Json.ToText()));
    }

    [Fact]
    public void AHalfThatIsNotANumberCannotBeWritten()
    {
        Assert.Throws<ArgumentException>(() => Mapper.Write(Half.NaN, Json.ToText()));
        Assert.Throws<ArgumentException>(() => Mapper.Write(new Rare { Half = Half.PositiveInfinity }, Json.ToText()));
        Assert.Throws<ArgumentException>(() => Mapper.Write(new[] { Half.NegativeInfinity }, Json.ToText()));
    }

    [Fact]
    public void TheHalfAndTheWideIntegersAreReadBackAsTheyWereWritten()
    {
        Rare model = new()
        {
            Half = (Half)1.5,
            Wide = Int128.MinValue,
            UnsignedWide = UInt128.MaxValue,
            Halves = [(Half)0.1, (Half)3],
            Wides = new Dictionary<string, Int128> { ["a"] = 7 },
        };

        Rare back = Mapper<Rare>.Map(Json.From(Mapper.Write(model, Json.ToText())))!;

        Assert.Equal(model.Half, back.Half);
        Assert.Equal(model.Wide, back.Wide);
        Assert.Equal(model.UnsignedWide, back.UnsignedWide);
        Assert.Equal(model.Halves, back.Halves);
        Assert.Equal(model.Wides, back.Wides);
    }
#endif
}
