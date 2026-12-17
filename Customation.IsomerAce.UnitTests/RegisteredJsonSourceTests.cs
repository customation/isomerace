using System.Text.Json;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A source registered for a type of its own: wherever a <see cref="Doc"/> is met,
/// it is read through the source, whichever front of the engine is asked.
/// </summary>
public sealed class RegisteredJsonSourceTests
{
    /// <summary>One JSON element. A type of this class's own, since the registry holds for the whole process.</summary>
    public sealed class Doc(JsonElement element)
    {
        public JsonElement Element => element;
    }

    private sealed class Place
    {
        public string? City { get; set; }

        public int Zip { get; set; }
    }

    private sealed class Person
    {
        public string? Name { get; set; }

        public int Age { get; set; }

        public string Nickname { get; set; } = "none";

        public Place? Home { get; set; }

        public List<int> Scores { get; set; } = [];
    }

    private sealed class Contact
    {
        public string? Name { get; set; }

        public string Note { get; set; } = "kept";

        public int Age { get; set; }
    }

    private sealed class Envelope
    {
        public string? Title { get; set; }

        public Doc? Payload { get; set; }

        public Doc? Absent { get; set; }

        public List<Doc> Items { get; set; } = [];

        public Doc[] Array { get; set; } = [];

        public IEnumerable<Doc> Sequence { get; set; } = [];
    }

    private sealed class EnvelopeDto
    {
        public string? Title { get; set; }

        public Person? Payload { get; set; }

        public Person? Absent { get; set; }

        public List<Person> Items { get; set; } = [];

        public Person[] Array { get; set; } = [];

        public IReadOnlyList<Person> Sequence { get; set; } = [];
    }

    private sealed class Pair
    {
        public string? Name { get; set; }

        public int Age { get; set; }
    }

    private sealed class PairWithDefaults
    {
        public string? Name { get; set; }

        public int Age { get; set; }

        public string Label { get; set; } = "plain";
    }

    private sealed class Names(IReadOnlyList<string> names) : IEquatable<Names>
    {
        public IReadOnlyList<string> List => names;

        public bool Equals(Names? other) => other != null && names.SequenceEqual(other.List);

        public override bool Equals(object? obj) => Equals(obj as Names);

        public override int GetHashCode() => names[0].GetHashCode();
    }

    private sealed class DocSource : Source<Doc>
    {
        public DocSource()
        {
            Convert<Doc, int>(static doc => doc.Element.GetInt32());
            Convert<Doc, string>(static doc => doc.Element.GetString()!);
            Convert<Doc, IEnumerable<Doc>>(static doc => doc.Element.EnumerateArray().Select(element => new Doc(element)));
        }

        public override string Description => "the properties of the JSON object";

        public override bool PrefixedValues => false;

        protected override SourceValue<Doc>? Find(IReadOnlyList<string> names)
            => Try<Names, Doc>(Property, new Names(names), $"Property '{Camel(names[0])}'");

        private static bool Property(Doc item, Names names, out Doc value)
        {
            if (item.Element.ValueKind == JsonValueKind.Object)
            {
                foreach (string name in names.List)
                {
                    if (item.Element.TryGetProperty(Camel(name), out JsonElement found) && found.ValueKind != JsonValueKind.Null)
                    {
                        value = new Doc(found);
                        return true;
                    }
                }
            }

            value = null!;
            return false;
        }

        private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
    }

    static RegisteredJsonSourceTests()
    {
        MapperSources.Add(new DocSource());
    }

    private static Doc Parse(string json) => new(JsonDocument.Parse(json).RootElement);

    private const string Ada = """{"name":"Ada","age":36,"home":{"city":"London","zip":1234},"scores":[3,4]}""";

    [Fact]
    public void MapperMapsAnItemThroughItsSource()
    {
        Person person = Mapper<Person>.Map(Parse(Ada));

        Assert.Equal("Ada", person.Name);
        Assert.Equal(36, person.Age);
        Assert.Equal("none", person.Nickname);
        Assert.Equal("London", person.Home!.City);
        Assert.Equal(1234, person.Home.Zip);
        Assert.Equal([3, 4], person.Scores);
    }

    [Fact]
    public void MapperMapsAnItemDeclaredAsObjectByWhatItReallyIs()
    {
        Person person = Mapper<Person>.Map((object)Parse(Ada));

        Assert.Equal("Ada", person.Name);
        Assert.Equal([3, 4], person.Scores);
    }

    [Fact]
    public void MapperFillsAnExistingTargetFromAnItem()
    {
        Contact existing = new() { Note = "mine", Age = 7 };

        Contact returned = Mapper<Contact>.Map(Parse("""{"name":"Ada"}"""), existing);

        Assert.Same(existing, returned);
        Assert.Equal("Ada", existing.Name);
        Assert.Equal("mine", existing.Note);
        Assert.Equal(7, existing.Age);
    }

    [Fact]
    public void MapperFillsAnExistingTargetFromAnItemDeclaredAsObject()
    {
        Contact existing = new();

        Mapper<Contact>.Map((object)Parse("""{"name":"Ada","age":3}"""), existing);

        Assert.Equal("Ada", existing.Name);
        Assert.Equal(3, existing.Age);
    }

    [Fact]
    public void ANullItemGivesTheDefaultAndLeavesATargetAsItIs()
    {
        Assert.Null(Mapper<Person>.Map((Doc)null!));
        Assert.Null(Mapper<Person>.Map((object?)null));

        Contact existing = new() { Note = "mine" };
        Assert.Same(existing, Mapper<Contact>.Map((Doc)null!, existing));
        Assert.Equal("mine", existing.Note);
    }

    [Fact]
    public void MapperMapsEveryItemOfAList()
    {
        Doc[] docs = [Parse("""{"name":"Ada"}"""), Parse("""{"name":"Bob"}""")];

        Assert.Equal(["Ada", "Bob"], Mapper<Person>.MapAll(docs).Select(person => person.Name));
        Assert.Equal(["Ada", "Bob"], Mapper<Person>.MapAll(new List<Doc>(docs)).Select(person => person.Name));
        Assert.Equal(["Ada", "Bob"], Mapper<Person>.MapAll(docs.Select(doc => doc)).Select(person => person.Name));
        Assert.Equal(["Ada", "Bob"], Mapper<Person>.MapAll((object)docs).Select(person => person.Name));
    }

    [Fact]
    public void AnItemIsOneItemAndNotAList()
    {
        // The item is a single value; a list of them is what MapAll takes.
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Person>.MapAll(Parse(Ada)));

        Assert.Equal("Doc is one item. Use Map.", error.Message);
    }

    [Fact]
    public void ThePairMapsThroughTheSourceToo()
    {
        Assert.Equal("Ada", Mapper<Doc, Pair>.Map(Parse(Ada)).Name);
        Assert.Equal(36, Mapper<Doc, Pair>.Compiled(Parse(Ada)).Age);
        Assert.Equal([36, 4], Mapper<Doc, Pair>.MapAll([Parse(Ada), Parse("""{"age":4}""")]).Select(pair => pair.Age));
        Assert.Equal("Ada", Mapper<Doc, Pair>.Map(Parse(Ada), new Pair()).Name);
    }

    [Fact]
    public void ThePairIsTakenFromTheDeclaredTypeToo()
    {
        Func<Doc, Pair> map = Mapper<Pair>.For(Parse(Ada));

        Assert.Equal(36, map(Parse(Ada)).Age);
    }

    [Fact]
    public void ASourceThatSaysItHasEveryNameLeavesNothingUnmapped()
    {
        Assert.Empty(Mapper<Doc, Pair>.UnmappedMembers);
    }

    [Fact]
    public void ThePairCanBeConfiguredToIgnoreAMember()
    {
        Mapper<Doc, Contact>.Configure(configure => configure.Ignore(contact => contact.Age));

        try
        {
            Contact contact = Mapper<Doc, Contact>.Map(Parse("""{"name":"Ada","age":36}"""));

            Assert.Equal("Ada", contact.Name);
            Assert.Equal(0, contact.Age);
        }
        finally
        {
            Mapper<Doc, Contact>.Configure(_ => { });
        }
    }

    [Fact]
    public void ThePairCanBeConfiguredToSetAMemberFromTheItem()
    {
        Mapper<Doc, PairWithDefaults>.Configure(configure => configure
            .Set(pair => pair.Label, doc => doc.Element.GetProperty("name").GetString() + "!"));

        try
        {
            PairWithDefaults pair = Mapper<Doc, PairWithDefaults>.Map(Parse(Ada));

            Assert.Equal("Ada!", pair.Label);
            Assert.Equal(36, pair.Age);
        }
        finally
        {
            Mapper<Doc, PairWithDefaults>.Configure(_ => { });
        }
    }

    [Fact]
    public void AMemberOfTheItemsTypeBecomesAnObjectThroughTheSource()
    {
        Envelope envelope = new() { Title = "mail", Payload = Parse(Ada) };

        EnvelopeDto dto = Mapper<Envelope, EnvelopeDto>.Map(envelope);

        Assert.Equal("mail", dto.Title);
        Assert.Equal("Ada", dto.Payload!.Name);
        Assert.Equal("London", dto.Payload.Home!.City);
        Assert.Null(dto.Absent);
    }

    [Fact]
    public void CollectionsOfTheItemsTypeBecomeCollectionsOfObjects()
    {
        Doc[] docs = [Parse("""{"name":"Ada"}"""), Parse("""{"name":"Bob","scores":[1]}""")];
        Envelope envelope = new() { Items = [.. docs], Array = docs, Sequence = docs.Select(doc => doc) };

        EnvelopeDto dto = Mapper<Envelope, EnvelopeDto>.Map(envelope);

        Assert.Equal(["Ada", "Bob"], dto.Items.Select(person => person.Name));
        Assert.Equal(["Ada", "Bob"], dto.Array.Select(person => person.Name));
        Assert.Equal(["Ada", "Bob"], dto.Sequence.Select(person => person.Name));
        Assert.Equal([1], dto.Items[1].Scores);
    }

    [Fact]
    public void AProjectionOfThePairIsNotSupported()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Mapper<Doc, Pair>.Projection);

        Assert.Equal("Property 'name' cannot be used for Pair.Name (String) in a query.", error.Message);
    }

    [Fact]
    public void AProjectionOfAnObjectHoldingTheItemIsNotSupportedEither()
    {
        Assert.Throws<NotSupportedException>(() => Mapper<Envelope, EnvelopeDto>.Projection);
    }
}
