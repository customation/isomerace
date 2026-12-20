namespace IsomerAce.UnitTests;

/// <summary>What is registered on <c>Mapper</c>: sources, conversions, and the two rules of the deep copy.</summary>
public sealed class MapperRegistrationTests
{
    // Registrations are for the process: each test has types of its own.
    public sealed class Ticket(string text)
    {
        public string Text => text;
    }

    private sealed class TicketSource : Source<Ticket>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<Ticket>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Text" => Of(static ticket => ticket.Text, "The text"),
            "Length" => Of(static ticket => ticket.Text.Length, "The length"),
            _ => null,
        };
    }

    public sealed class Summary
    {
        public string? Text { get; set; }

        public int Length { get; set; }
    }

    public readonly record struct Meters(double Value);

    public sealed class Trip
    {
        public Meters Distance { get; set; }
    }

    public sealed class TripRow
    {
        public double Distance { get; set; }
    }

    public readonly record struct Tag(string Name);

    public sealed class Tagged
    {
        public string? Label { get; set; }
    }

    public sealed class TaggedModel
    {
        public Tag Tag { get; set; }
    }

    public sealed class Logger;

    public sealed class Service
    {
        public Logger Log = new();

        public List<int> Numbers = [1];
    }

    public sealed class Handle
    {
        public int Number;
    }

    public sealed class Holder
    {
        public Handle? Handle;
    }

    public sealed class NullGiver;

    public sealed class NullHolder
    {
        public NullGiver? Given = new();
    }

    [Fact]
    public void AddSourceMakesTheEngineReadItemsOfTheTypeThroughTheSource()
    {
        Mapper.AddSource(new TicketSource());

        Summary summary = Mapper<Summary>.Map(new Ticket("hello"))!;

        Assert.Equal(("hello", 5), (summary.Text, summary.Length));
        Assert.Equal([5, 2], Mapper<Summary>.MapAll(new List<Ticket> { new("hello"), new("hi") }).Select(item => item.Length));
    }

    [Fact]
    public void AddConversionWithOneParameterIsUsedWhereTheTypesDiffer()
    {
        Mapper.AddConversion<Meters, double>(meters => meters.Value);

        Assert.Equal(12.5, Mapper<TripRow>.Map(new Trip { Distance = new Meters(12.5) })!.Distance);
    }

    [Fact]
    public void AddConversionWithAValueForTheCallIsUsedWithWith()
    {
        Mapper.AddConversion<string, string, Tag>((label, prefix) => new Tag(prefix + label));

        TaggedModel model = Mapper<TaggedModel>.With("tag-").Map(new TaggedLabel { Tag = "x" })!;

        Assert.Equal(new Tag("tag-x"), model.Tag);
    }

    public sealed class TaggedLabel
    {
        public string? Tag { get; set; }
    }

    [Fact]
    public void ShareOnCopyPassesTheObjectsOfTheTypeOn()
    {
        Mapper.ShareOnCopy<Logger>();
        Service service = new();

        Service copy = Mapper<Service>.DeepCopy(service);

        Assert.Same(service.Log, copy.Log);
        Assert.NotSame(service.Numbers, copy.Numbers);
    }

    [Fact]
    public void CopyWithCopiesTheObjectsOfTheTypeByTheFunction()
    {
        Mapper.CopyWith<Handle>(handle => new Handle { Number = handle.Number + 100 });

        Holder copy = Mapper<Holder>.DeepCopy(new Holder { Handle = new Handle { Number = 1 } });

        Assert.Equal(101, copy.Handle!.Number);
    }

    [Fact]
    public void AFunctionThatGivesNullIsAnErrorThatNamesTheMethodThatRegisteredIt()
    {
        Mapper.CopyWith<NullGiver>(_ => null!);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<NullHolder>.DeepCopy(new NullHolder()));

        Assert.Contains("Mapper.CopyWith<NullGiver>", error.Message);
    }

    [Fact]
    public void ANullSourceOrCopyFunctionIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper.AddSource<Ticket>(null!));
        Assert.Throws<ArgumentNullException>(() => Mapper.CopyWith<Handle>(null!));
    }

    public sealed class Gauge
    {
        public int Reading { get; set; }
    }

    [Fact]
    public void ANullConversionIsRefusedInBothForms()
    {
        Assert.Equal("convert", Assert.Throws<ArgumentNullException>(() => Mapper.AddConversion<Gauge, string>(null!)).ParamName);
        Assert.Equal("convert", Assert.Throws<ArgumentNullException>(() => Mapper.AddConversion<Gauge, Ticket, string>(null!)).ParamName);
    }
}
