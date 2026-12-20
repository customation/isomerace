using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using IsomerAce.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

/// <summary>
/// The attributes of System.Text.Json that the JSON source and target honour, both ways:
/// <c>[JsonPropertyName]</c> and <c>[JsonIgnore]</c> with each of its conditions, on properties,
/// fields, constructor parameters and nested members, held against what <see cref="JsonSerializer"/> does.
/// </summary>
public sealed class JsonAttributeTests
{
    private static readonly JsonSerializerOptions Fields = new() { IncludeFields = true };

    public sealed class Renamed
    {
        [JsonPropertyName("full_name")]
        public string? Name { get; set; }

        [JsonPropertyName("Id")]
        public int Number { get; set; }

        public int Plain { get; set; }
    }

    public sealed class Aliased
    {
        [JsonPropertyName("n")]
        [SourceName("legacy")]
        public string? Other { get; set; }
    }

    public sealed class Cased
    {
        [JsonPropertyName("BigName")]
        public int Big { get; set; }

        public int SmallName { get; set; }
    }

    public sealed class Ignored
    {
        public int Kept { get; set; }

        [JsonIgnore]
        public int Plain { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Always)]
        public int Always { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int Never { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? ByNull { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public int ByDefault { get; set; }
    }

#if NET10_0_OR_GREATER
    public sealed class OneWay
    {
        public int Kept { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
        public int OnlyRead { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenReading)]
        public int OnlyWritten { get; set; }
    }
#endif

    public sealed class WithFields
    {
        [JsonPropertyName("f")]
        public int Field = 1;

        [JsonIgnore]
        public int Hidden = 2;

        public int Open = 3;
    }

    public sealed record Person(
        [property: JsonPropertyName("first_name")] string? First,
        [property: JsonIgnore] int Secret = 7,
        int Age = 1);

    public sealed class Child
    {
        [JsonPropertyName("c_id")]
        public int Id { get; set; }

        [JsonIgnore]
        public string? Note { get; set; }
    }

    public sealed class Parent
    {
        [JsonPropertyName("the_child")]
        public Child? Only { get; set; }

        [JsonPropertyName("kids")]
        public List<Child> Many { get; set; } = [];

        [JsonIgnore]
        public Child? Skipped { get; set; }

        [JsonPropertyName("tags")]
        public Dictionary<string, int> Counts { get; set; } = [];
    }

    [Fact]
    public void APropertyNameIsWrittenAsItIsAndNotChangedByTheNamingPolicy()
    {
        Renamed value = new() { Name = "A", Number = 3, Plain = 4 };

        Assert.Equal("""{"full_name":"A","Id":3,"Plain":4}""", Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(value), Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal("""{"full_name":"A","Id":3,"plain":4}""", Mapper.Write(value, Json.ToText(Writing.Web)));
        Assert.Equal(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Mapper.Write(value, Json.ToText(Writing.Web)));
        Assert.Equal("""{"full_name":"A","Id":3,"PLAIN":4}""", Mapper.Write(value, Json.ToText(new Writing(new UpperPolicy()))));
    }

    [Fact]
    public void APropertyNameIsTheOnlyNameAMemberIsReadFrom()
    {
        Renamed read = Mapper<Renamed>.Map(Json.From("""{"full_name":"A","Id":3,"plain":4}"""))!;
        Renamed own = Mapper<Renamed>.Map(Json.From("""{"Name":"B","name":"C","Number":5,"number":6,"id":7}"""))!;

        Assert.Equal("A", read.Name);
        Assert.Equal(3, read.Number);
        Assert.Equal(4, read.Plain);
        Assert.Null(own.Name);
        Assert.Equal(0, own.Number);

        Renamed expected = JsonSerializer.Deserialize<Renamed>("""{"full_name":"A","Id":3,"Plain":4}""")!;

        Assert.Equal(expected.Name, read.Name);
        Assert.Equal(expected.Number, read.Number);
    }

    [Fact]
    public void TheNamingPolicyDoesNotChangeAPropertyNameWhenReading()
    {
        JsonSource camel = new(JsonNamingPolicy.CamelCase);
        Cased exact = Mapper<Cased>.Map(Json.From("""{"BigName":1,"smallName":2}""", camel))!;
        Cased wrong = Mapper<Cased>.Map(Json.From("""{"bigName":1,"SmallName":2}""", camel))!;

        Assert.Equal(1, exact.Big);
        Assert.Equal(2, exact.SmallName);
        Assert.Equal(0, wrong.Big);
        Assert.Equal(2, wrong.SmallName);
    }

    [Fact]
    public void SourceNamesComeAfterThePropertyNameAndTheMembersOwnNameIsNotTried()
    {
        Assert.Equal("a", Mapper<Aliased>.Map(Json.From("""{"n":"a","legacy":"b"}"""))!.Other);
        Assert.Equal("b", Mapper<Aliased>.Map(Json.From("""{"legacy":"b"}"""))!.Other);
        Assert.Null(Mapper<Aliased>.Map(Json.From("""{"Other":"c","other":"d"}"""))!.Other);
    }

    [Fact]
    public void AFailureNamesThePropertyAsTheAttributeGivesIt()
    {
        DataException failure = Assert.Throws<DataException>(() => Mapper<Renamed>.Map(Json.From("""{"Id":"x"}""")));

        Assert.StartsWith("Property 'Id' could not be read into Renamed.Number (Int32): ", failure.Message);

        failure = Assert.Throws<DataException>(() => Mapper<Aliased>.Map(Json.From("""{"n":5}""")));
        Assert.StartsWith("Property 'n' could not be read into Aliased.Other (String): ", failure.Message);
    }

    [Fact]
    public void AnIgnoredMemberIsNeitherWrittenNorReadWhateverTheConditionSaysAboutValues()
    {
        Ignored value = new() { Kept = 1, Plain = 2, Always = 3, Never = 4, ByNull = "x", ByDefault = 5 };

        Assert.Equal("""{"Kept":1,"Never":4,"ByNull":"x","ByDefault":5}""", Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(value), Mapper.Write(value, Json.ToText(Writing.Default)));

        Ignored read = Mapper<Ignored>.Map(Json.From("""{"Kept":1,"Plain":2,"Always":3,"Never":4,"ByNull":"x","ByDefault":5}"""))!;
        Ignored expected = JsonSerializer.Deserialize<Ignored>("""{"Kept":1,"Plain":2,"Always":3,"Never":4,"ByNull":"x","ByDefault":5}""")!;

        Assert.Equal(0, read.Plain);
        Assert.Equal(0, read.Always);
        Assert.Equal(4, read.Never);
        Assert.Equal("x", read.ByNull);
        Assert.Equal(5, read.ByDefault);
        Assert.Equal(expected.Plain, read.Plain);
        Assert.Equal(expected.Always, read.Always);
        Assert.Equal(expected.Never, read.Never);
        Assert.Equal(expected.ByNull, read.ByNull);
        Assert.Equal(expected.ByDefault, read.ByDefault);
    }

    [Fact]
    public void AValueCannotBeLeftOutByWhatItHoldsSoTheseConditionsAreReadAndAlwaysWritten()
    {
        Ignored value = new() { Kept = 1 };

        // The target cannot leave out one member by its value: a documented difference from the serializer.
        Assert.Equal("""{"Kept":1,"Never":0,"ByNull":null,"ByDefault":0}""", Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal("""{"Kept":1,"Never":0}""", JsonSerializer.Serialize(value));
    }

#if NET10_0_OR_GREATER
    [Fact]
    public void AMemberIgnoredOnWritingIsReadAndOneIgnoredOnReadingIsWritten()
    {
        OneWay value = new() { Kept = 1, OnlyRead = 2, OnlyWritten = 3 };

        Assert.Equal("""{"Kept":1,"OnlyWritten":3}""", Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(value), Mapper.Write(value, Json.ToText(Writing.Default)));

        OneWay read = Mapper<OneWay>.Map(Json.From("""{"Kept":1,"OnlyRead":2,"OnlyWritten":3}"""))!;
        OneWay expected = JsonSerializer.Deserialize<OneWay>("""{"Kept":1,"OnlyRead":2,"OnlyWritten":3}""")!;

        Assert.Equal(2, read.OnlyRead);
        Assert.Equal(0, read.OnlyWritten);
        Assert.Equal(expected.OnlyRead, read.OnlyRead);
        Assert.Equal(expected.OnlyWritten, read.OnlyWritten);
    }
#endif

    [Fact]
    public void FieldsAreRenamedAndIgnoredAsPropertiesAre()
    {
        WithFields value = new() { Field = 10, Hidden = 20, Open = 30 };

        Assert.Equal("""{"f":10,"Open":30}""", Mapper.Write(value, Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(value, Fields), Mapper.Write(value, Json.ToText(Writing.Default)));

        WithFields read = Mapper<WithFields>.Map(Json.From("""{"f":10,"Field":11,"Hidden":20,"Open":30}"""))!;

        Assert.Equal(10, read.Field);
        Assert.Equal(2, read.Hidden);
        Assert.Equal(30, read.Open);

        WithFields expected = JsonSerializer.Deserialize<WithFields>("""{"f":10,"Field":11,"Hidden":20,"Open":30}""", Fields)!;

        Assert.Equal(expected.Field, read.Field);
        Assert.Equal(expected.Hidden, read.Hidden);
    }

    [Fact]
    public void ARecordIsBuiltFromTheNamesTheAttributesGiveAndAnIgnoredParameterGetsItsDefault()
    {
        Person read = Mapper<Person>.Map(Json.From("""{"first_name":"Ada","Secret":99,"Age":3}"""))!;
        Person expected = JsonSerializer.Deserialize<Person>("""{"first_name":"Ada","Secret":99,"Age":3}""")!;

        Assert.Equal("Ada", read.First);
        Assert.Equal(7, read.Secret);
        Assert.Equal(3, read.Age);
        Assert.Equal(expected, read);

        Person own = Mapper<Person>.Map(Json.From("""{"First":"x","first":"y","Age":4}"""))!;
        Person ownExpected = JsonSerializer.Deserialize<Person>("""{"First":"x","first":"y","Age":4}""")!;

        Assert.Null(own.First);
        Assert.Equal(4, own.Age);
        Assert.Equal(ownExpected, own);

        Assert.Equal("""{"first_name":"Ada","Age":3}""", Mapper.Write(new Person("Ada", 5, 3), Json.ToText(Writing.Default)));
        Assert.Equal(JsonSerializer.Serialize(new Person("Ada", 5, 3)), Mapper.Write(new Person("Ada", 5, 3), Json.ToText(Writing.Default)));
    }

    [Fact]
    public void NestedObjectsCollectionsAndDictionariesFollowTheAttributes()
    {
        Parent value = new()
        {
            Only = new Child { Id = 1, Note = "n" },
            Many = [new Child { Id = 2 }, new Child { Id = 3 }],
            Skipped = new Child { Id = 4 },
            Counts = new Dictionary<string, int> { ["Key"] = 5 },
        };

        string text = Mapper.Write(value, Json.ToText(Writing.Default));

        Assert.Equal("""{"the_child":{"c_id":1},"kids":[{"c_id":2},{"c_id":3}],"tags":{"Key":5}}""", text);
        Assert.Equal(JsonSerializer.Serialize(value), text);
        Assert.Equal(JsonSerializer.Serialize(value, new JsonSerializerOptions(JsonSerializerDefaults.Web)), Mapper.Write(value, Json.ToText(Writing.Web)));

        Parent read = Mapper<Parent>.Map(Json.From(text))!;

        Assert.Equal(1, read.Only!.Id);
        Assert.Null(read.Only.Note);
        Assert.Equal([2, 3], read.Many.Select(child => child.Id));
        Assert.Null(read.Skipped);
        Assert.Equal(5, read.Counts["Key"]);

        Parent skipped = Mapper<Parent>.Map(Json.From("""{"Skipped":{"c_id":9},"skipped":{"c_id":9}}"""))!;

        Assert.Null(skipped.Skipped);
    }

    [Fact]
    public void AModelThatUsesThemIsReadBackAsItWasWritten()
    {
        Parent value = new()
        {
            Only = new Child { Id = 1 },
            Many = [new Child { Id = 2 }],
            Counts = new Dictionary<string, int> { ["a"] = 1, ["B"] = 2 },
        };
        Renamed renamed = new() { Name = "A", Number = 3, Plain = 4 };
        Person person = new("Ada", 7, 3);

        Parent back = Mapper<Parent>.Map(Json.From(Mapper.Write(value, Json.ToText())))!;

        Assert.Equal(Mapper.Write(value, Json.ToText()), Mapper.Write(back, Json.ToText()));
        Assert.Equal(Mapper.Write(renamed, Json.ToText()), Mapper.Write(Mapper<Renamed>.Map(Json.From(Mapper.Write(renamed, Json.ToText()))), Json.ToText()));
        Assert.Equal(person, Mapper<Person>.Map(Json.From(Mapper.Write(person, Json.ToText()))));
        Assert.Equal(person, Mapper<Person>.MapAll(Json.From(Mapper.WriteAll(new[] { person }, Json.ToText())))[0]);
    }

    [Fact]
    public void ARowOrADictionaryIsNotAskedAboutAttributes()
    {
        // Names that are not members of a type are written as they are.
        Assert.Equal("""{"full_name":1,"Name":2}""", Mapper.Write(new Dictionary<string, int> { ["full_name"] = 1, ["Name"] = 2 }, Json.ToText(Writing.Default)));
    }

    private sealed class UpperPolicy : JsonNamingPolicy
    {
        public override string ConvertName(string name) => name.ToUpperInvariant();
    }
}
