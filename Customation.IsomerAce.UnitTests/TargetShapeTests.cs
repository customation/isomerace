using Customation.IsomerAce.Data;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Data;

namespace Customation.IsomerAce.UnitTests;

/// <summary>What kinds of target a row mapper can build, and how members find their column.</summary>
public class TargetShapeTests
{
    public enum Status
    {
        Open = 1,
        Closed = 2,
    }

    private record OrderRecord(int Id, string? Customer, decimal? Total, Status Status = Status.Closed, int Priority = 7);

    private record OrderRecordWithExtras(int Id)
    {
        public string? Customer { get; set; }
        public decimal Total { get; init; }
    }

    private struct OrderStruct
    {
        public int Id { get; set; }
        public string? Customer;
        public decimal? Total { get; set; }
    }

    private readonly record struct OrderRecordStruct(int Id, string? Customer);

    private class OrderWithFields
    {
        public int Id;
        public string? Customer;
        public readonly decimal Total = -1;
        public const int Constant = 0;
    }

    private class OrderWithAttributes
    {
        [Column("order_no")]
        public int Id { get; set; }

        [SourceName("buyer")]
        private string? _customer;

        public string? Customer => _customer;

        [NotMapped]
        public decimal Total { get; set; } = -1;

        internal int Priority { get; set; } = -1;
    }

    private class Naming
    {
        public int UserId { get; set; }
        public string? First_Name { get; set; }
        public string? LASTNAME { get; set; }
    }

    private class Base
    {
        public int Id { get; private set; }
        public virtual string? Customer { get; set; }
    }

    private class Derived : Base
    {
        public override string? Customer { get; set; }
        public decimal Total { get; set; }
    }

    private static DataTable Orders()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Customer", typeof(string));
        table.Columns.Add("Total", typeof(decimal));
        table.Columns.Add("Status", typeof(int));
        table.Rows.Add(1, "Ada", 12.5m, 1);
        table.Rows.Add(2, DBNull.Value, DBNull.Value, DBNull.Value);
        return table;
    }

    /// <summary>The same rows through both sources: a reader and the table's rows.</summary>
    private static List<List<T>> Both<T>(DataTable table)
    {
        using DbDataReader reader = table.CreateDataReader();
        return [Mapper<T>.MapAll(reader), Mapper<T>.MapAll(table)];
    }

    [Fact]
    public void BuildsRecordsThroughTheirConstructor()
    {
        foreach (List<OrderRecord> orders in Both<OrderRecord>(Orders()))
        {
            Assert.Equal(new OrderRecord(1, "Ada", 12.5m, Status.Open, 7), orders[0]);

            // Null columns give the parameter type's default, not the parameter's declared default.
            Assert.Equal(new OrderRecord(2, null, null, default, 7), orders[1]);
        }
    }

    [Fact]
    public void SetsMembersTheConstructorDidNotTake()
    {
        foreach (List<OrderRecordWithExtras> orders in Both<OrderRecordWithExtras>(Orders()))
        {
            Assert.Equal(new OrderRecordWithExtras(1) { Customer = "Ada", Total = 12.5m }, orders[0]);
            Assert.Equal(new OrderRecordWithExtras(2), orders[1]);
        }
    }

    [Fact]
    public void BuildsStructs()
    {
        foreach (List<OrderStruct> orders in Both<OrderStruct>(Orders()))
        {
            Assert.Equal((1, "Ada", 12.5m), (orders[0].Id, orders[0].Customer, orders[0].Total));
            Assert.Equal((2, null, null), (orders[1].Id, orders[1].Customer, orders[1].Total));
        }

        foreach (List<OrderRecordStruct> orders in Both<OrderRecordStruct>(Orders()))
        {
            Assert.Equal([new OrderRecordStruct(1, "Ada"), new OrderRecordStruct(2, null)], orders);
        }
    }

    [Fact]
    public void SetsPublicFieldsButNotReadOnlyOnes()
    {
        foreach (List<OrderWithFields> orders in Both<OrderWithFields>(Orders()))
        {
            Assert.Equal((1, "Ada", -1m), (orders[0].Id, orders[0].Customer, orders[0].Total));
        }
    }

    [Fact]
    public void SetsInheritedAndOverriddenProperties()
    {
        foreach (List<Derived> orders in Both<Derived>(Orders()))
        {
            Assert.Equal((1, "Ada", 12.5m), (orders[0].Id, orders[0].Customer, orders[0].Total));
        }
    }

    [Fact]
    public void HonoursColumnNotMappedAndBindingOnPrivateMembers()
    {
        DataTable table = new();
        table.Columns.Add("order_no", typeof(int));
        table.Columns.Add("buyer", typeof(string));
        table.Columns.Add("Total", typeof(decimal));
        table.Columns.Add("Priority", typeof(int));
        table.Rows.Add(1, "Ada", 12.5m, 3);

        foreach (List<OrderWithAttributes> orders in Both<OrderWithAttributes>(table))
        {
            Assert.Equal((1, "Ada", -1m, -1), (orders[0].Id, orders[0].Customer, orders[0].Total, orders[0].Priority));
        }
    }

    [Fact]
    public void MatchesNamesIgnoringCaseAndUnderscores()
    {
        DataTable table = new();
        table.Columns.Add("user_id", typeof(int));
        table.Columns.Add("FirstName", typeof(string));
        table.Columns.Add("last_name", typeof(string));
        table.Rows.Add(1, "Ada", "Lovelace");

        foreach (List<Naming> people in Both<Naming>(table))
        {
            Assert.Equal((1, "Ada", "Lovelace"), (people[0].UserId, people[0].First_Name, people[0].LASTNAME));
        }
    }

    [Fact]
    public void AnExactNameBeatsAnUnderscoreMatch()
    {
        DataTable table = new();
        table.Columns.Add("user_id", typeof(int));
        table.Columns.Add("UserId", typeof(int));
        table.Rows.Add(1, 2);

        foreach (List<Naming> people in Both<Naming>(table))
        {
            Assert.Equal(2, people[0].UserId);
        }
    }

    [Fact]
    public void ReadsSingleValuesFromTheFirstColumn()
    {
        DataTable table = Orders();

        Assert.Equal([[1, 2], [1, 2]], Both<int>(table));
        Assert.Equal([[1L, 2L], [1L, 2L]], Both<long>(table));
        Assert.Equal([["1", "2"], ["1", "2"]], Both<string>(table));

        table.Columns["Status"]!.SetOrdinal(0);
        Assert.Equal([[Status.Open, default], [Status.Open, default]], Both<Status>(table));
        Assert.Equal([[Status.Open, null], [Status.Open, null]], Both<Status?>(table));
        Assert.Equal([[1, null], [1, null]], Both<int?>(table));

        table.Columns["Customer"]!.SetOrdinal(0);
        Assert.Equal([["Ada", null], ["Ada", null]], Both<string?>(table));
    }

    [Fact]
    public void ASingleValueNeedsAColumn()
    {
        Assert.Throws<InvalidOperationException>(() => Mapper<int>.MapAll(new DataTable()));
    }
}
