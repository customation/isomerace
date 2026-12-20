using System.Data;
using System.Globalization;

namespace IsomerAce.UnitTests;

/// <summary>
/// A source that folds, and says which of its lines is null and which is no
/// line of values: <c>MapAll</c> and <c>Stream</c> skip the one and report the other.
/// </summary>
public sealed class SourceItemFoldTests
{
    private sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private readonly record struct Field(string Name, int Start, int Width);

    /// <summary>A line of "-" is null; a line that starts with "#" is a comment and no object.</summary>
    private sealed class ExportSource : Source<string>
    {
        private static readonly Field[] Layout = [new("Id", 0, 3), new("LinesId", 3, 3), new("LinesProduct", 6, 8)];

        public override bool Folds => true;

        protected override bool IsNull(string item) => item == "-";

        protected override string? NotAnObject(string item) => item.StartsWith("#", StringComparison.Ordinal) ? "A comment has no values." : null;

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

    private static string Row(string id, string lineId, string product) => id.PadRight(3) + lineId.PadRight(3) + product.PadRight(8);

    [Fact]
    public void ANullLineHoldsNothingInAFoldAndInAStream()
    {
        ExportSource source = new();
        string[] lines = [Row("1", "10", "Bolt"), "-", Row("1", "11", "Nut"), Row("2", "12", "Gear")];

        List<Order> all = Mapper<Order>.MapAll(source.Items(lines));
        List<Order> streamed = [.. Mapper<Order>.Stream(source.Items(lines))];

        foreach (List<Order> orders in new[] { all, streamed })
        {
            Assert.Equal([1, 2], orders.Select(order => order.Id));
            Assert.Equal(["Bolt", "Nut"], orders[0].Lines.Select(line => line.Product));
        }
    }

    [Fact]
    public void ARefusedLineInAFoldIsReportedAsTheTypeThatCouldNotBeRead()
    {
        ExportSource source = new();
        string[] lines = [Row("1", "10", "Bolt"), "# note"];

        DataException all = Assert.Throws<DataException>(() => Mapper<Order>.MapAll(source.Items(lines)));
        DataException streamed = Assert.Throws<DataException>(() => Mapper<Order>.Stream(source.Items(lines)).ToList());

        Assert.Equal("Order could not be read: A comment has no values.", all.Message);
        Assert.Equal("Order could not be read: A comment has no values.", streamed.Message);
    }
}
