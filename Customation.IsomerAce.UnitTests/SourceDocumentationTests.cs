using System.Data;
using System.Globalization;
using System.Text.Json;

namespace Customation.IsomerAce.UnitTests;

/// <summary>The examples of docs/sources.md, as they are written there.</summary>
public sealed class SourceDocumentationTests
{
    public sealed class Person
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public DateTime Born { get; set; }

        public decimal Score { get; set; }

        public int Age { get; set; }

        public Home? Home { get; set; }
    }

    public sealed class Home
    {
        public string? City { get; set; }
    }

    public sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    public sealed class Ticket(string text)
    {
        public string Text => text;
    }

    public sealed class Summary
    {
        public string? Text { get; set; }

        public int Length { get; set; }
    }

    public sealed class Letters
    {
        public string? C { get; set; }

        public string? B { get; set; }

        public string? A { get; set; }
    }

    public sealed class LetterSource : Source<string>
    {
        public List<string> Log { get; } = [];

        public override bool ReadsInOrder => true;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            int index = Array.FindIndex(["A", "B", "C"], letter => string.Equals(letter, names[0], StringComparison.OrdinalIgnoreCase));

            return index < 0
                ? null
                : Of(line =>
                {
                    Log.Add(names[0]);
                    return line.Substring(index, 1);
                }, $"Position {index}").At(index);
        }
    }

    public sealed class TicketSource : Source<Ticket>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<Ticket>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Text" => Of(static ticket => ticket.Text, "The text"),
            "Length" => Of(static ticket => ticket.Text.Length, "The length"),
            _ => null,
        };
    }

    public readonly record struct Field(string Name, int Start, int Width);

    public class LineSource(params Field[] layout) : Source<string>
    {
        protected Field[] Fields => layout;

        public override string Description => "the line's fields";

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                foreach (Field field in layout)
                {
                    if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return Of<Field, string>(Text, field, $"Field '{field.Name}' at {field.Start}")
                            .Unless(IsBlank, field)
                            .Or<Field, int>(ToInt, field)
                            .Or<Field, decimal>(ToDecimal, field);
                    }
                }
            }

            return null;
        }

        private static string Text(string line, Field field) => line.Substring(field.Start, field.Width).Trim();

        private static bool IsBlank(string line, Field field) => Text(line, field).Length == 0;

        private static int ToInt(string line, Field field) => int.Parse(Text(line, field), CultureInfo.InvariantCulture);

        private static decimal ToDecimal(string line, Field field) => decimal.Parse(Text(line, field), CultureInfo.InvariantCulture);
    }

    public sealed class NamedLineSource(params Field[] layout) : LineSource(layout)
    {
        protected override IReadOnlyList<string>? Names => [.. Fields.Select(column => column.Name)];
    }

    public sealed class JsonSource : Source<JsonElement>
    {
        public JsonSource()
        {
            Convert<JsonElement, int>(static element => element.GetInt32());
            Convert<JsonElement, long>(static element => element.GetInt64());
            Convert<JsonElement, decimal>(static element => element.GetDecimal());
            Convert<JsonElement, double>(static element => element.GetDouble());
            Convert<JsonElement, bool>(static element => element.GetBoolean());
            Convert<JsonElement, Guid>(static element => element.GetGuid());
            Convert<JsonElement, DateTime>(static element => element.GetDateTime());
            Convert<JsonElement, string>(static element => element.GetString()!);
            Convert<JsonElement, IEnumerable<JsonElement>>(static element => element.EnumerateArray());
        }

        public override string Description => "the properties of the JSON object";

        public override bool PrefixedValues => false;

        protected override SourceValue<JsonElement>? Find(IReadOnlyList<string> names)
            => Try<PropertyNames, JsonElement>(Property, new PropertyNames(names), $"Property '{Camel(names[0])}'");

        private static bool Property(JsonElement item, PropertyNames names, out JsonElement value)
        {
            if (item.ValueKind == JsonValueKind.Object)
            {
                foreach (string name in names.List)
                {
                    if (item.TryGetProperty(Camel(name), out value) && value.ValueKind != JsonValueKind.Null)
                    {
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }

        private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
    }

    public sealed class PropertyNames(IReadOnlyList<string> names) : IEquatable<PropertyNames>
    {
        public IReadOnlyList<string> List => names;

        public bool Equals(PropertyNames? other) => other != null && names.SequenceEqual(other.List);

        public override bool Equals(object? obj) => Equals(obj as PropertyNames);

        public override int GetHashCode() => names[0].GetHashCode();
    }

    public sealed class ExportSource : Source<string>
    {
        private static readonly Field[] Layout =
        [
            new("Id", 0, 3), new("Customer", 3, 8), new("LinesId", 11, 3), new("LinesProduct", 14, 8),
        ];

        public override bool Folds => true;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                foreach (Field field in Layout)
                {
                    if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return Of<Field, string>(Text, field, $"Field '{field.Name}'")
                            .Unless(IsBlank, field)
                            .Or<Field, int>(ToInt, field);
                    }
                }
            }

            return null;
        }

        private static string Text(string line, Field field) => line.Substring(field.Start, field.Width).Trim();

        private static bool IsBlank(string line, Field field) => Text(line, field).Length == 0;

        private static int ToInt(string line, Field field) => int.Parse(Text(line, field), CultureInfo.InvariantCulture);
    }

    [Fact]
    public void TheFixedWidthExampleMapsALine()
    {
        LineSource people = new(new("Id", 0, 4), new("Name", 4, 12), new("Born", 16, 10), new("Score", 26, 8));

        Person ada = people.Map<Person>("42  Ada         1815-12-10123.5   ");

        Assert.Equal(42, ada.Id);
        Assert.Equal("Ada", ada.Name);
        Assert.Equal(new DateTime(1815, 12, 10), ada.Born);
        Assert.Equal(123.5m, ada.Score);
    }

    [Fact]
    public void TheNamesExampleFillsATupleByPositionAndTakesTheFirstValueForAScalar()
    {
        NamedLineSource people = new(new("Id", 0, 4), new("Name", 4, 12));

        Assert.Equal((42, "Ada"), people.Map<(int, string)>("42  Ada         "));
        Assert.Equal(42, people.Map<int>("42  Ada         "));
    }

    [Fact]
    public void TheReadsInOrderExampleReadsEachValueOnceInTheSourcesOrder()
    {
        LetterSource letters = new();

        Letters result = letters.Map<Letters>("xyz");

        Assert.Equal(["A", "B", "C"], letters.Log);
        Assert.Equal(("x", "y", "z"), (result.A, result.B, result.C));
    }

    [Fact]
    public void TheJsonExampleMapsAnObjectWithAnObjectInIt()
    {
        JsonSource json = new();

        Person person = json.Map<Person>(JsonDocument.Parse("""{"name":"Ada","age":36,"home":{"city":"London"}}""").RootElement);

        Assert.Equal("Ada", person.Name);
        Assert.Equal(36, person.Age);
        Assert.Equal("London", person.Home!.City);
    }

    [Fact]
    public void TheRegistrationExampleReadsAnItemThroughItsSourceWhereverItIsMet()
    {
        MapperSources.Add(new TicketSource());
        Ticket ticket = new("hello");

        Summary summary = Mapper<Summary>.Map(ticket);
        List<Summary> all = Mapper<Summary>.MapAll(new List<Ticket> { ticket, new("hi") });
        Summary filled = Mapper<Summary>.Map(ticket, new Summary { Text = "old" });
        Summary byPair = Mapper<Ticket, Summary>.Map(ticket);

        Assert.Equal(("hello", 5), (summary.Text, summary.Length));
        Assert.Equal([5, 2], all.Select(item => item.Length));
        Assert.Equal("hello", filled.Text);
        Assert.Equal(5, byPair.Length);
    }

    [Fact]
    public void TheFailureExampleNamesTheValueAndTheMember()
    {
        LineSource people = new(new Field("Id", 0, 4));

        DataException error = Assert.Throws<DataException>(() => people.Map<Person>("x   "));

        Assert.StartsWith("Field 'Id' at 0 could not be read into Person.Id (Int32): ", error.Message, StringComparison.Ordinal);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void TheFoldingExampleCollectsLinesAndStreamsOrders()
    {
        string[] lines =
        [
            "1  Ada     10 Bolt    ",
            "1  Ada     11 Nut     ",
            "2  Bob             ",
        ];

        List<Order> orders = new ExportSource().MapAll<Order>(lines);
        List<Order> streamed = [];

        foreach (Order order in new ExportSource().Stream<Order>(lines))
        {
            streamed.Add(order);
        }

        Assert.Equal([2, 0], orders.Select(order => order.Lines.Count));
        Assert.Equal([2, 0], streamed.Select(order => order.Lines.Count));
    }
}
