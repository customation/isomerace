using Customation.IsomerAce.Data;
using System.Data.Common;
using System.Data;

namespace Customation.IsomerAce.UnitTests;

public class RowMappingTests
{
    public enum Colour
    {
        Red = 1,
        Green = 2,
    }

    private class Customer
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public int? Age { get; set; }
        public decimal Balance { get; set; }
        public DateTime Created { get; set; }
        public Colour Colour { get; set; }
        public Colour? SecondColour { get; set; }

        [SourceName("cust_ref")]
        [SourceName("customer_reference")]
        public Guid Reference { get; set; }

        public string NotInResult { get; set; } = "untouched";
        public string ReadOnly { get; } = "read-only";
        public string PrivateSetter { get; private set; } = "private";
    }

    private class NoUsableConstructor(int id, string somethingElse)
    {
        public int Id { get; set; } = id;
        public string SomethingElse { get; set; } = somethingElse;
    }

    private static readonly Guid Reference1 = Guid.Parse("7b0e4f0a-7d5f-4b53-9a0c-6b6f6b1d2c11");
    private static readonly Guid Reference2 = Guid.Parse("0f2f8a44-0d0d-45a8-8d38-0a5d5c9f7e22");

    private static DataTable CustomerTable(string referenceColumn = "cust_ref")
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Age", typeof(int));
        table.Columns.Add("Balance", typeof(decimal));
        table.Columns.Add("Created", typeof(DateTime));
        table.Columns.Add("Colour", typeof(int));
        table.Columns.Add("SecondColour", typeof(int));
        table.Columns.Add(referenceColumn, typeof(Guid));
        table.Columns.Add("ReadOnly", typeof(string));
        table.Columns.Add("PrivateSetter", typeof(string));
        table.Columns.Add("Unmapped", typeof(string));

        table.Rows.Add(1, "Ada", 36, 12.50m, new DateTime(2011, 9, 8), 2, 1, Reference1, "x", "x", "x");
        table.Rows.Add(2, DBNull.Value, DBNull.Value, 0m, new DateTime(2026, 12, 15), 1, DBNull.Value, Reference2, "y", "y", "y");
        return table;
    }

    private static void AssertCustomers(List<Customer> customers)
    {
        Assert.Equal(2, customers.Count);

        Customer ada = customers[0];
        Assert.Equal(1, ada.Id);
        Assert.Equal("Ada", ada.Name);
        Assert.Equal(36, ada.Age);
        Assert.Equal(12.50m, ada.Balance);
        Assert.Equal(new DateTime(2011, 9, 8), ada.Created);
        Assert.Equal(Colour.Green, ada.Colour);
        Assert.Equal(Colour.Red, ada.SecondColour);
        Assert.Equal(Reference1, ada.Reference);
        Assert.Equal("untouched", ada.NotInResult);
        Assert.Equal("read-only", ada.ReadOnly);
        Assert.Equal("x", ada.PrivateSetter);

        Customer second = customers[1];
        Assert.Equal(2, second.Id);
        Assert.Null(second.Name);
        Assert.Null(second.Age);
        Assert.Equal(0m, second.Balance);
        Assert.Equal(Colour.Red, second.Colour);
        Assert.Null(second.SecondColour);
        Assert.Equal(Reference2, second.Reference);
    }

    [Fact]
    public void MapsFromDataTable()
    {
        List<Customer> customers = Mapper<Customer>.MapAll(CustomerTable());

        AssertCustomers(customers);
    }

    [Fact]
    public void MapsFromDataRow()
    {
        DataTable table = CustomerTable();
        List<Customer> customers = [Mapper<Customer>.Map(table.Rows[0]), Mapper<Customer>.Map(table.Rows[1])];

        AssertCustomers(customers);
    }

    [Fact]
    public void MapsFromDataReader()
    {
        using DbDataReader reader = CustomerTable().CreateDataReader();

        List<Customer> customers = Mapper<Customer>.MapAll(reader);

        AssertCustomers(customers);
    }

    [Fact]
    public async Task MapsFromDataReaderAsync()
    {
#if !NETFRAMEWORK
        await
#endif
        using DbDataReader reader = CustomerTable().CreateDataReader();

        List<Customer> customers = await Mapper<Customer>.MapAllAsync(reader);

        AssertCustomers(customers);
    }

    [Fact]
    public void EmptyReaderGivesEmptyList()
    {
        DataTable table = CustomerTable();
        table.Rows.Clear();
        using DbDataReader reader = table.CreateDataReader();

        Assert.Empty(Mapper<Customer>.MapAll(reader));
    }

    [Theory]
    [InlineData("cust_ref")]
    [InlineData("customer_reference")]
    public void BindsToAnyColumnNamedByAnAttribute(string referenceColumn)
    {
        DataTable table = CustomerTable(referenceColumn);
        using DbDataReader reader = table.CreateDataReader();

        Assert.Equal(Reference1, Mapper<Customer>.Map(table.Rows[0]).Reference);
        Assert.Equal(Reference1, Mapper<Customer>.MapAll(reader)[0].Reference);
    }

    [Fact]
    public void FallsBackToThePropertyNameWhenNoAttributeColumnExists()
    {
        DataTable table = CustomerTable("Reference");

        Assert.Equal(Reference1, Mapper<Customer>.Map(table.Rows[0]).Reference);
    }

    [Fact]
    public void MatchesColumnNamesWithoutRegardToCase()
    {
        DataTable table = new();
        table.Columns.Add("ID", typeof(int));
        table.Columns.Add("name", typeof(string));
        table.Rows.Add(7, "Ada");
        using DbDataReader reader = table.CreateDataReader();

        Customer fromRow = Mapper<Customer>.Map(table.Rows[0]);
        Customer fromReader = Mapper<Customer>.MapAll(reader)[0];

        Assert.Equal((7, "Ada"), (fromRow.Id, fromRow.Name));
        Assert.Equal((7, "Ada"), (fromReader.Id, fromReader.Name));
    }

    [Fact]
    public void ConvertsColumnValuesToThePropertyType()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(long));
        table.Columns.Add("Name", typeof(int));
        table.Columns.Add("Age", typeof(short));
        table.Columns.Add("Balance", typeof(double));
        table.Columns.Add("Created", typeof(string));
        table.Columns.Add("Colour", typeof(string));
        table.Columns.Add("SecondColour", typeof(byte));
        table.Rows.Add(5L, 42, (short)36, 12.5d, "2011-09-08", "Green", (byte)1);
        using DbDataReader reader = table.CreateDataReader();

        Customer fromRow = Mapper<Customer>.Map(table.Rows[0]);
        Customer fromReader = Mapper<Customer>.MapAll(reader)[0];

        foreach (Customer customer in new[] { fromRow, fromReader })
        {
            Assert.Equal(5, customer.Id);
            Assert.Equal("42", customer.Name);
            Assert.Equal(36, customer.Age);
            Assert.Equal(12.5m, customer.Balance);
            Assert.Equal(new DateTime(2011, 9, 8), customer.Created);
            Assert.Equal(Colour.Green, customer.Colour);
            Assert.Equal(Colour.Red, customer.SecondColour);
        }
    }

    [Fact]
    public void SaysWhichColumnAndMemberFailed()
    {
        DataTable table = new();
        table.Columns.Add("Reference", typeof(int));
        table.Rows.Add(1);
        using DbDataReader reader = table.CreateDataReader();

        DataException fromRow = Assert.Throws<DataException>(() => Mapper<Customer>.Map(table.Rows[0]));
        DataException fromReader = Assert.Throws<DataException>(() => Mapper<Customer>.MapAll(reader));

        foreach (DataException exception in new[] { fromRow, fromReader })
        {
            Assert.StartsWith("Column 'Reference' (Int32) could not be read into Customer.Reference (Guid)", exception.Message);
            Assert.IsType<InvalidCastException>(exception.InnerException);
        }
    }

    [Fact]
    public void ThrowsWhenNoConstructorCanBeFilled()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
            () => Mapper<NoUsableConstructor>.Map(table.Rows[0]));

        Assert.Contains(nameof(NoUsableConstructor), exception.Message);
    }

    [Fact]
    public void OneReflectorServesResultsOfDifferentShapes()
    {
        DataTable idFirst = new();
        idFirst.Columns.Add("Id", typeof(int));
        idFirst.Columns.Add("Name", typeof(string));
        idFirst.Rows.Add(1, "Ada");
        DataTable nameFirst = new();
        nameFirst.Columns.Add("Name", typeof(string));
        nameFirst.Columns.Add("Id", typeof(long));
        nameFirst.Rows.Add("Grace", 2L);

        for (int round = 0; round < 2; round++)
        {
            using DbDataReader first = idFirst.CreateDataReader();
            using DbDataReader second = nameFirst.CreateDataReader();
            Customer ada = Mapper<Customer>.MapAll(first)[0];
            Customer grace = Mapper<Customer>.MapAll(second)[0];
            Customer adaRow = Mapper<Customer>.Map(idFirst.Rows[0]);
            Customer graceRow = Mapper<Customer>.Map(nameFirst.Rows[0]);

            Assert.Equal((1, "Ada"), (ada.Id, ada.Name));
            Assert.Equal((2, "Grace"), (grace.Id, grace.Name));
            Assert.Equal((1, "Ada"), (adaRow.Id, adaRow.Name));
            Assert.Equal((2, "Grace"), (graceRow.Id, graceRow.Name));
        }
    }

    [Fact]
    public void RowReaderMapsTheCurrentRow()
    {
        using DbDataReader reader = CustomerTable().CreateDataReader();
        Func<DbDataReader, Customer> read = Mapper<Customer>.For(reader);

        Assert.True(reader.Read());
        Assert.Equal("Ada", read(reader).Name);
        Assert.True(reader.Read());
        Assert.Equal(2, read(reader).Id);
    }
}
