using System.Data;
using System.Globalization;

namespace IsomerAce.UnitTests;

/// <summary>
/// A source of one's own that folds: the lines of a joined export are an order
/// and one of its lines each, and the lines of an order are one object. Also
/// handed out as the lines come. Nothing here is registered.
/// </summary>
public sealed class SourceFoldTests
{
    private sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Customer
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private readonly record struct Field(string Name, int Start, int Width);

    /// <summary>One order and one of its lines per line of text; a blank line number is an order without lines.</summary>
    private sealed class ExportSource(bool folds = true) : Source<string>
    {
        private static readonly Field[] Layout =
        [
            new("Id", 0, 3), new("Customer", 3, 8), new("LinesId", 11, 3), new("LinesProduct", 14, 8), new("LinesQuantity", 22, 3),
        ];

        public override string Description => "the export line's fields";

        public override bool Folds => folds;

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

    private static string Row(string id, string customer, string lineId, string product, string quantity)
        => id.PadRight(3) + customer.PadRight(8) + lineId.PadRight(3) + product.PadRight(8) + quantity.PadRight(3);

    private static readonly string[] Export =
    [
        Row("1", "Ada", "10", "Bolt", "2"),
        Row("1", "Ada", "11", "Nut", "5"),
        Row("2", "Bob", "", "", ""),
        Row("3", "Cy", "12", "Gear", "1"),
        Row("1", "Ada", "13", "Cog", "9"),
    ];

    private static readonly ExportSource Source = new();

    [Fact]
    public void LinesWithTheSameKeyAreOneObjectWhetherTheyComeTogetherOrNot()
    {
        List<Order> orders = Mapper<Order>.MapAll(Source.Items(Export));

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal(["Ada", "Bob", "Cy"], orders.Select(order => order.Customer));
        Assert.Equal([10, 11, 13], orders[0].Lines.Select(line => line.Id));
        Assert.Equal(["Bolt", "Nut", "Cog"], orders[0].Lines.Select(line => line.Product));
        Assert.Equal([2, 5, 9], orders[0].Lines.Select(line => line.Quantity));
    }

    [Fact]
    public void AnObjectWhoseLineNumberIsBlankHasNoLines()
    {
        List<Order> orders = Mapper<Order>.MapAll(Source.Items(Export));

        Assert.Empty(orders[1].Lines);
        Assert.Equal([12], orders[2].Lines.Select(line => line.Id));
    }

    [Fact]
    public void OneLineOnItsOwnGivesTheObjectWithTheOneLineItHolds()
    {
        Order order = Mapper<Order>.Map(Source.Item(Export[1]));

        Assert.Equal(1, order.Id);
        Assert.Equal([11], order.Lines.Select(line => line.Id));
    }

    [Fact]
    public void ATargetThatCollectsNothingIsMappedLineByLine()
    {
        List<Customer> customers = Mapper<Customer>.MapAll(Source.Items(Export));

        Assert.Equal([1, 1, 2, 3, 1], customers.Select(customer => customer.Id));
    }

    [Fact]
    public void ASourceThatDoesNotFoldMapsEveryLineOnItsOwn()
    {
        List<Order> orders = Mapper<Order>.MapAll(new ExportSource(folds: false).Items(Export));

        // Nothing is collected: a line is an order, and Lines is left as the constructor made it.
        Assert.Equal([1, 1, 2, 3, 1], orders.Select(order => order.Id));
        Assert.All(orders, order => Assert.Empty(order.Lines));
    }

    [Fact]
    public void NoLinesGiveNoObjects()
    {
        Assert.Empty(Mapper<Order>.MapAll(Source.Items([])));
        Assert.Empty(Mapper<Order>.Stream(Source.Items([])));
    }

    [Fact]
    public void ANullLineIsPassedOverWhenTheLinesFold()
    {
        List<Order> orders = Mapper<Order>.MapAll(Source.Items([Export[0], null!, Export[1]]));

        Assert.Single(orders);
        Assert.Equal(2, orders[0].Lines.Count);
    }

    // ---- streaming ----------------------------------------------------------------------------

    /// <summary>The lines in order, noting how many have been taken from them.</summary>
    private static IEnumerable<string> Counting(string[] lines, List<int> taken)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            taken.Add(i + 1);
            yield return lines[i];
        }
    }

    private static readonly string[] Together =
    [
        Row("1", "Ada", "10", "Bolt", "2"),
        Row("1", "Ada", "11", "Nut", "5"),
        Row("1", "Ada", "13", "Cog", "9"),
        Row("2", "Bob", "", "", ""),
        Row("3", "Cy", "12", "Gear", "1"),
    ];

    [Fact]
    public void AnObjectIsHandedOutBeforeTheLinesAreAllTaken()
    {
        List<int> taken = [];
        using IEnumerator<Order> orders = Mapper<Order>.Stream(Source.Items(Counting(Together, taken))).GetEnumerator();

        Assert.Empty(taken);
        Assert.True(orders.MoveNext());

        // The first line of the next order is what finishes this one.
        Assert.Equal(4, taken[^1]);
        Assert.Equal(1, orders.Current.Id);
        Assert.Equal([10, 11, 13], orders.Current.Lines.Select(line => line.Id));

        Assert.True(orders.MoveNext());
        Assert.Equal(5, taken[^1]);
        Assert.Equal(2, orders.Current.Id);
        Assert.Empty(orders.Current.Lines);

        Assert.True(orders.MoveNext());
        Assert.Equal(3, orders.Current.Id);
        Assert.False(orders.MoveNext());
    }

    [Fact]
    public void StreamingGivesWhatMapAllGivesWhenTheLinesComeTogether()
    {
        List<Order> streamed = [.. Mapper<Order>.Stream(Source.Items(Together))];
        List<Order> all = Mapper<Order>.MapAll(Source.Items(Together));

        Assert.Equal(all.Select(order => order.Id), streamed.Select(order => order.Id));
        Assert.Equal(all.Select(order => order.Lines.Count), streamed.Select(order => order.Lines.Count));
    }

    [Fact]
    public void LinesOfAnObjectThatComeApartAreAnErrorAfterTheObjectsBeforeThem()
    {
        List<Order> handedOut = [];

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (Order order in Mapper<Order>.Stream(Source.Items(Export)))
            {
                handedOut.Add(order);
            }
        });

        // Order 1 comes again after orders 2 and 3: the three before it are whole, and handed out first.
        Assert.Equal([1, 2, 3], handedOut.Select(order => order.Id));
        Assert.Equal(
            "The rows of Order 1 do not come together: an Order is handed out when its rows end, and this one had been handed out. "
            + "Order the rows so that those of each Order follow one another, or read them all before folding.",
            error.Message);
    }

    [Fact]
    public void ALineThatCannotBeReadComesAfterTheObjectItsKeyFinished()
    {
        string[] lines = [Together[0], Together[1], Row("2", "Bob", "x", "Bolt", "2")];
        List<Order> handedOut = [];

        DataException error = Assert.Throws<DataException>(() =>
        {
            foreach (Order order in Mapper<Order>.Stream(Source.Items(lines)))
            {
                handedOut.Add(order);
            }
        });

        Assert.Equal([1], handedOut.Select(order => order.Id));
        Assert.StartsWith("Field 'LinesId' could not be read into Line.Id", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALineThatCannotBeReadWithNoObjectFinishedIsAnErrorAtOnce()
    {
        string[] lines = [Row("1", "Ada", "x", "Bolt", "2")];
        List<Order> handedOut = [];

        Assert.Throws<DataException>(() =>
        {
            foreach (Order order in Mapper<Order>.Stream(Source.Items(lines)))
            {
                handedOut.Add(order);
            }
        });

        Assert.Empty(handedOut);
    }

    [Fact]
    public void ATargetThatCollectsNothingIsStreamedLineByLine()
    {
        List<int> taken = [];
        using IEnumerator<Customer> customers = Mapper<Customer>.Stream(Source.Items(Counting(Together, taken))).GetEnumerator();

        Assert.True(customers.MoveNext());
        Assert.Equal([1], taken);
        Assert.Equal(1, customers.Current.Id);

        Assert.True(customers.MoveNext());
        Assert.Equal([1, 2], taken);
    }

    [Fact]
    public void StreamingNeedsItems()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper<Order>.Stream(Source.Items(null!)));
    }

    [Fact]
    public void ATargetThatCannotBeBuiltIsAnErrorWhenStreamingIsAskedFor()
    {
        // The method is made when Stream is called, not when its result is first read.
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Stubborn>.Stream(new ExportSource().Items([])));

        Assert.Equal(
            "IsomerAce.UnitTests.SourceFoldTests+Stubborn cannot be built: it has no parameterless constructor, and no constructor whose parameters can all be filled from the export line's fields.",
            error.Message);
    }

    private sealed class Stubborn
    {
        public Stubborn(IDisposable resource)
        {
            Resource = resource;
        }

        public IDisposable Resource { get; }
    }
}
