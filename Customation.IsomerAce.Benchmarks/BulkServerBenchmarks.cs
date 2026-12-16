using BenchmarkDotNet.Attributes;
using Customation.IsomerAce.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Npgsql;
using NpgsqlTypes;
using System.Data;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// 10,000 rows of five columns written to a temporary table on SQL Server:
/// from objects and from a CSV file held in memory. The table is created once
/// on the benchmark's connection and emptied at the start of every call. The
/// connection string comes from ISOMERACE_SQLSERVER, and defaults to the local
/// default instance.
/// </summary>
/// <remarks>
/// The hand-written code builds a DataTable from the objects inside the
/// benchmark, as people do, and hands it to SqlBulkCopy. Dapper takes the
/// list as the parameters of one insert, which it runs once per row.
/// </remarks>
[MemoryDiagnoser]
public class BulkSqlServerBenchmarks
{
    private const string InsertSql = "insert into #Product (Id, Name, Price, Created, Active) values (@Id, @Name, @Price, @Created, @Active)";

    private SqlConnection _connection = null!;
    private List<Product> _rows = null!;
    private byte[] _csv = null!;

    [GlobalSetup]
    public void Setup()
    {
        _rows = BulkData.Rows();
        _csv = BulkData.Csv(_rows);

        _connection = new SqlConnection(
            Environment.GetEnvironmentVariable("ISOMERACE_SQLSERVER")
            ?? "Server=.;Database=tempdb;Integrated Security=true;TrustServerCertificate=true");
        _connection.Open();

        DbConnectionExtensions.Execute(_connection,
            "create table #Product (Id int not null primary key, Name nvarchar(200) not null, Price decimal(18,2) not null, Created datetime2 not null, Active bit not null)");

        HandWritten();
        string expected = Summary();

        (string, Func<long>)[] contenders =
        [
            ("IsomerAce, objects", IsomerAceObjects),
            ("IsomerAce, CSV file to table", IsomerAceCsv),
            ("Dapper Execute with a list", DapperList),
        ];

        foreach ((string name, Func<long> run) in contenders)
        {
            long count = run();
            string actual = Summary();

            if (count != BulkData.RowCount || actual != expected)
            {
                throw new InvalidOperationException($"{name} left a different table.\nExpected: {expected}\nActual:   {actual} (returned {count})");
            }
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _connection.Dispose();

    private string Summary()
    {
        using SqlCommand command = _connection.CreateCommand();
        command.CommandText = "select concat(count(*), ' ', sum(Id), ' ', sum(Price), ' ', min(Created), ' ', max(Created), ' ', sum(cast(Active as int)), ' ', sum(len(Name))) from #Product";
        return (string)command.ExecuteScalar()!;
    }

    private void Empty() => DbConnectionExtensions.Execute(_connection, "truncate table #Product");

    [Benchmark(Baseline = true, Description = "Hand-written: SqlBulkCopy with a DataTable")]
    public long HandWritten()
    {
        Empty();

        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Price", typeof(decimal));
        table.Columns.Add("Created", typeof(DateTime));
        table.Columns.Add("Active", typeof(bool));

        foreach (Product row in _rows)
        {
            table.Rows.Add(row.Id, row.Name, row.Price, row.Created, row.Active);
        }

        using SqlBulkCopy copy = new(_connection) { DestinationTableName = "#Product" };
        foreach (DataColumn column in table.Columns)
        {
            copy.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        }

        copy.WriteToServer(table);
        return table.Rows.Count;
    }

    [Benchmark(Description = "IsomerAce, objects")]
    public long IsomerAceObjects()
    {
        Empty();
        return _connection.BulkInsert("#Product", _rows);
    }

    [Benchmark(Description = "IsomerAce, CSV file to table")]
    public long IsomerAceCsv()
    {
        Empty();
        using MemoryStream stream = new(_csv, writable: false);
        using Customation.IsomerAce.Data.CsvReader reader = Csv.Read(stream);
        return _connection.BulkInsert("#Product", reader);
    }

    [Benchmark(Description = "Dapper Execute with a list")]
    public long DapperList()
    {
        Empty();
        return _connection.Execute(InsertSql, _rows);
    }
}

/// <summary>
/// The same 10,000 rows written to a temporary table on PostgreSQL. The
/// connection string comes from ISOMERACE_POSTGRES, and defaults to a local
/// database, user and password all named isomerace.
/// </summary>
/// <remarks>
/// The hand-written code is a binary COPY with a typed write per value.
/// Dates are of kind Unspecified, as "timestamp without time zone" wants.
/// </remarks>
[MemoryDiagnoser]
public class BulkPostgresBenchmarks
{
    private const string InsertSql = "insert into product_bench (id, name, price, created, active) values (@Id, @Name, @Price, @Created, @Active)";

    private NpgsqlConnection _connection = null!;
    private List<Product> _rows = null!;
    private byte[] _csv = null!;

    [GlobalSetup]
    public void Setup()
    {
        _rows = BulkData.Rows();
        _csv = BulkData.Csv(_rows);

        _connection = new NpgsqlConnection(
            Environment.GetEnvironmentVariable("ISOMERACE_POSTGRES")
            ?? "Host=localhost;Database=isomerace;Username=isomerace;Password=isomerace");
        _connection.Open();

        DbConnectionExtensions.Execute(_connection,
            "create temp table product_bench (id integer not null primary key, name text not null, price numeric(18,2) not null, created timestamp not null, active boolean not null)");

        HandWritten();
        string expected = Summary();

        (string, Func<long>)[] contenders =
        [
            ("IsomerAce, objects", IsomerAceObjects),
            ("IsomerAce, CSV file to table", IsomerAceCsv),
            ("Dapper Execute with a list", DapperList),
        ];

        foreach ((string name, Func<long> run) in contenders)
        {
            long count = run();
            string actual = Summary();

            if (count != BulkData.RowCount || actual != expected)
            {
                throw new InvalidOperationException($"{name} left a different table.\nExpected: {expected}\nActual:   {actual} (returned {count})");
            }
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _connection.Dispose();

    private string Summary()
    {
        using NpgsqlCommand command = _connection.CreateCommand();
        command.CommandText = "select concat(count(*), ' ', sum(id), ' ', sum(price), ' ', min(created), ' ', max(created), ' ', sum(active::int), ' ', sum(length(name))) from product_bench";
        return (string)command.ExecuteScalar()!;
    }

    private void Empty() => DbConnectionExtensions.Execute(_connection, "truncate table product_bench");

    [Benchmark(Baseline = true, Description = "Hand-written: binary import")]
    public long HandWritten()
    {
        Empty();

        using NpgsqlBinaryImporter import = _connection.BeginBinaryImport("copy product_bench (id, name, price, created, active) from stdin (format binary)");

        foreach (Product row in _rows)
        {
            import.StartRow();
            import.Write(row.Id, NpgsqlDbType.Integer);
            import.Write(row.Name, NpgsqlDbType.Text);
            import.Write(row.Price, NpgsqlDbType.Numeric);
            import.Write(row.Created, NpgsqlDbType.Timestamp);
            import.Write(row.Active, NpgsqlDbType.Boolean);
        }

        return (long)import.Complete();
    }

    [Benchmark(Description = "IsomerAce, objects")]
    public long IsomerAceObjects()
    {
        Empty();
        return _connection.BulkInsert("product_bench", _rows);
    }

    [Benchmark(Description = "IsomerAce, CSV file to table")]
    public long IsomerAceCsv()
    {
        Empty();
        using MemoryStream stream = new(_csv, writable: false);
        using Customation.IsomerAce.Data.CsvReader reader = Csv.Read(stream);
        return _connection.BulkInsert("product_bench", reader);
    }

    [Benchmark(Description = "Dapper Execute with a list")]
    public long DapperList()
    {
        Empty();
        return _connection.Execute(InsertSql, _rows);
    }
}
