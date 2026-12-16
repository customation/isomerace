using BenchmarkDotNet.Attributes;
using Customation.IsomerAce.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using System.Text;

namespace Customation.IsomerAce.Benchmarks;

public sealed class Product
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public decimal Price { get; set; }

    public DateTime Created { get; set; }

    public bool Active { get; set; }
}

/// <summary>The rows every bulk benchmark inserts, as objects and as the same rows in a CSV file.</summary>
internal static class BulkData
{
    public const int RowCount = 10_000;

    /// <summary>Every tenth name is quoted in the file, with a comma and a doubled quote in it.</summary>
    public static List<Product> Rows()
    {
        DateTime start = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        List<Product> rows = new(RowCount);

        for (int i = 1; i <= RowCount; i++)
        {
            rows.Add(new Product
            {
                Id = i,
                Name = i % 10 == 0 ? $"Widget, \"{i}\"" : $"Widget {i}",
                Price = i * 37 % 100_000 / 100m,
                Created = start.AddSeconds(i * 61L),
                Active = i % 3 != 0,
            });
        }

        return rows;
    }

    /// <param name="activeAsNumber">Writes Active as 1 and 0: SQLite's column is an integer, and a CSV field is converted to its type.</param>
    public static byte[] Csv(List<Product> rows, bool activeAsNumber = false)
    {
        StringBuilder text = new();
        text.Append("Id,Name,Price,Created,Active\n");

        foreach (Product row in rows)
        {
            string name = row.Name.Contains('"') ? "\"" + row.Name.Replace("\"", "\"\"") + "\"" : row.Name;
            text.Append(row.Id.ToString(CultureInfo.InvariantCulture)).Append(',').Append(name).Append(',')
                .Append(row.Price.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(row.Created.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
                .Append(activeAsNumber ? (row.Active ? "1" : "0") : (row.Active ? "true" : "false")).Append('\n');
        }

        return new UTF8Encoding(false).GetBytes(text.ToString());
    }
}

/// <summary>
/// 10,000 rows of five columns inserted into a table on in-memory SQLite, in
/// one transaction: from objects, and from a CSV file held in memory.
/// </summary>
/// <remarks>
/// Every benchmark empties the table and inserts inside one transaction that
/// it commits. The hand-written insert is one prepared command with five
/// parameters. Entity Framework Core takes a new context per call on the same
/// connection and transaction. SQLite has no bulk path of its own, so
/// IsomerAce too runs one prepared insert here; what differs is the work
/// around it.
/// </remarks>
[MemoryDiagnoser]
public class BulkBenchmarks
{
    private const string InsertSql = "insert into Product (Id, Name, Price, Created, Active) values (@Id, @Name, @Price, @Created, @Active)";

    private SqliteConnection _connection = null!;
    private List<Product> _rows = null!;
    private byte[] _csv = null!;

    private sealed class ProductContext(DbContextOptions<ProductContext> options) : DbContext(options)
    {
        public DbSet<Product> Products => Set<Product>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Product>().ToTable("Product").Property(product => product.Id).ValueGeneratedNever();
        }
    }

    [GlobalSetup]
    public void Setup()
    {
        _rows = BulkData.Rows();
        _csv = BulkData.Csv(_rows, activeAsNumber: true);

        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        using (SqliteCommand command = _connection.CreateCommand())
        {
            command.CommandText = "create table Product (Id integer primary key, Name text not null, Price numeric not null, Created text not null, Active integer not null)";
            command.ExecuteNonQuery();
        }

        // After each contender the table must hold the rows the baseline leaves in it.
        (string, Func<long>)[] contenders =
        [
            ("IsomerAce, objects", IsomerAceObjects),
            ("Dapper Execute with a list", DapperList),
            ("EF Core AddRange", EntityFramework),
            ("IsomerAce, CSV file to table", IsomerAceCsv),
            ("Sylvan reader + hand-written insert, CSV file to table", SylvanCsv),
        ];

        HandWritten();
        string expected = Summary();
        Console.WriteLine("CREATED hand-written: " + Created());
        if (!expected.StartsWith($"{BulkData.RowCount} "))
        {
            throw new InvalidOperationException($"Hand-written: prepared insert left {expected}, expected {BulkData.RowCount} rows.");
        }

        foreach ((string name, Func<long> run) in contenders)
        {
            long count = run();
            string actual = Summary();
            Console.WriteLine($"CREATED {name}: {Created()}");

            if (count != BulkData.RowCount || actual != expected)
            {
                throw new InvalidOperationException($"{name} left a different table.\nExpected: {expected}\nActual:   {actual} (returned {count})");
            }
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _connection.Dispose();

    /// <summary>Count, sum of Id, sum of Price, count of active rows and total length of the names.</summary>
    private string Summary()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select count(*), sum(Id), round(sum(Price), 2), sum(Active), sum(length(Name)) from Product";
        using SqliteDataReader reader = command.ExecuteReader();
        reader.Read();
        return string.Join(" ", Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture)));
    }

    /// <summary>The first and last Created as the database stores them (text); shown, not compared.</summary>
    private string Created()
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select min(Created) || ' | ' || max(Created) from Product";
        return (string)command.ExecuteScalar()!;
    }

    private SqliteTransaction Begin()
    {
        SqliteTransaction transaction = _connection.BeginTransaction();
        using SqliteCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "delete from Product";
        command.ExecuteNonQuery();
        return transaction;
    }

    private SqliteCommand PreparedInsert(SqliteTransaction transaction)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InsertSql;
        command.Parameters.Add("@Id", SqliteType.Integer);
        command.Parameters.Add("@Name", SqliteType.Text);
        command.Parameters.Add("@Price", SqliteType.Text);
        command.Parameters.Add("@Created", SqliteType.Text);
        command.Parameters.Add("@Active", SqliteType.Integer);
        command.Prepare();
        return command;
    }

    [Benchmark(Baseline = true, Description = "Hand-written: prepared insert")]
    public long HandWritten()
    {
        using SqliteTransaction transaction = Begin();
        using SqliteCommand command = PreparedInsert(transaction);

        foreach (Product row in _rows)
        {
            command.Parameters[0].Value = row.Id;
            command.Parameters[1].Value = row.Name;
            command.Parameters[2].Value = row.Price.ToString(CultureInfo.InvariantCulture);
            command.Parameters[3].Value = row.Created.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            command.Parameters[4].Value = row.Active ? 1 : 0;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
        return _rows.Count;
    }

    [Benchmark(Description = "IsomerAce, objects")]
    public long IsomerAceObjects()
    {
        using SqliteTransaction transaction = Begin();
        long count = _connection.BulkInsert("Product", _rows, transaction);
        transaction.Commit();
        return count;
    }

    [Benchmark(Description = "Dapper Execute with a list")]
    public long DapperList()
    {
        using SqliteTransaction transaction = Begin();
        int count = _connection.Execute(InsertSql, _rows, transaction);
        transaction.Commit();
        return count;
    }

    [Benchmark(Description = "EF Core AddRange")]
    public long EntityFramework()
    {
        using SqliteTransaction transaction = Begin();
        using ProductContext context = new(new DbContextOptionsBuilder<ProductContext>().UseSqlite(_connection).Options);
        context.Database.UseTransaction(transaction);
        context.AddRange(_rows);
        int count = context.SaveChanges();
        transaction.Commit();
        return count;
    }

    [Benchmark(Description = "IsomerAce, CSV file to table")]
    public long IsomerAceCsv()
    {
        using SqliteTransaction transaction = Begin();
        using MemoryStream stream = new(_csv, writable: false);
        using Customation.IsomerAce.Data.CsvReader reader = Csv.Read(stream);
        long count = _connection.BulkInsert("Product", reader, transaction);
        transaction.Commit();
        return count;
    }

    [Benchmark(Description = "Sylvan reader + hand-written insert, CSV file to table")]
    public long SylvanCsv()
    {
        using SqliteTransaction transaction = Begin();
        using SqliteCommand command = PreparedInsert(transaction);
        using MemoryStream stream = new(_csv, writable: false);
        using StreamReader text = new(stream, Encoding.UTF8);
        using Sylvan.Data.Csv.CsvDataReader reader = Sylvan.Data.Csv.CsvDataReader.Create(text);
        long count = 0;

        while (reader.Read())
        {
            command.Parameters[0].Value = reader.GetInt32(0);
            command.Parameters[1].Value = reader.GetString(1);
            command.Parameters[2].Value = reader.GetDecimal(2).ToString(CultureInfo.InvariantCulture);
            command.Parameters[3].Value = reader.GetDateTime(3).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            command.Parameters[4].Value = reader.GetInt32(4);
            command.ExecuteNonQuery();
            count++;
        }

        transaction.Commit();
        return count;
    }
}
