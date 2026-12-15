using BenchmarkDotNet.Attributes;
using Customation.IsomerAce.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using System.Globalization;

namespace Customation.IsomerAce.Benchmarks;

public sealed class FoldOrder
{
    public int Id { get; set; }

    public string Customer { get; set; } = "";

    public List<FoldLine> Lines { get; set; } = [];
}

public sealed class FoldLine
{
    public int Id { get; set; }

    public int OrderId { get; set; }

    public string Product { get; set; } = "";

    public int Quantity { get; set; }
}

/// <summary>
/// A join folded into parents with children, on in-memory SQLite: about 1,000
/// rows of orders and their lines, into orders that each hold their lines.
/// </summary>
/// <remarks>
/// The hand-written loop relies on the rows of an order coming together, and
/// reads an order only on its first row: the least that can be done. Dapper
/// takes the usual way with it: both objects are made from every row and a
/// dictionary keeps the first order of each key. Entity Framework Core takes
/// a LINQ query with an Include, without change tracking, and writes its own SQL.
/// </remarks>
[MemoryDiagnoser]
public class FoldBenchmarks
{
    private const string Sql = """
        select o.Id, o.Customer, l.Id as LinesId, l.OrderId as LinesOrderId, l.Product as LinesProduct, l.Quantity as LinesQuantity
        from Orders o left join Lines l on l.OrderId = o.Id
        order by o.Id, l.Id
        """;

    private const string SqlNotTogether = """
        select o.Id, o.Customer, l.Id as LinesId, l.OrderId as LinesOrderId, l.Product as LinesProduct, l.Quantity as LinesQuantity
        from Orders o left join Lines l on l.OrderId = o.Id
        order by l.Quantity, o.Id, l.Id
        """;

    private const string DapperSql = """
        select o.Id, o.Customer, l.Id, l.OrderId, l.Product, l.Quantity
        from Orders o left join Lines l on l.OrderId = o.Id
        order by o.Id, l.Id
        """;

    private SqliteConnection _connection = null!;
    private SqliteCommand _command = null!;
    private OrderContext _entityFramework = null!;

    /// <summary>Lines per order; the number of orders makes it about 1,000 rows.</summary>
    [Params(1, 5, 25)]
    public int LinesPerOrder { get; set; }

    private sealed class OrderContext(DbContextOptions<OrderContext> options) : DbContext(options)
    {
        public DbSet<FoldOrder> Orders => Set<FoldOrder>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<FoldOrder>().ToTable("Orders").HasMany(order => order.Lines).WithOne().HasForeignKey(line => line.OrderId);
            modelBuilder.Entity<FoldLine>().ToTable("Lines");
        }
    }

    [GlobalSetup]
    public void Setup()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        Run("create table Orders (Id integer primary key, Customer text not null)");
        Run("create table Lines (Id integer primary key, OrderId integer not null, Product text not null, Quantity integer not null)");

        using SqliteTransaction transaction = _connection.BeginTransaction();
        int line = 0;
        for (int order = 1; order <= 1000 / LinesPerOrder; order++)
        {
            Run($"insert into Orders values ({order}, 'Customer {order}')");

            for (int i = 0; i < LinesPerOrder; i++)
            {
                line++;
                Run(string.Create(CultureInfo.InvariantCulture, $"insert into Lines values ({line}, {order}, 'Product {line % 97}', {1 + line % 7})"));
            }
        }

        transaction.Commit();

        _command = _connection.CreateCommand();
        _command.CommandText = Sql;
        _entityFramework = new OrderContext(new DbContextOptionsBuilder<OrderContext>().UseSqlite(_connection).Options);

        Check.Same(HandWritten(), ("Dapper", Dapper()), ("IsomerAce", IsomerAce()), ("EF Core", EntityFramework()));

        // Not together: the same orders with the same lines, in another order.
        List<FoldOrder> apart = IsomerAceNotTogether();
        Check.Same(
            HandWritten().Select(order => $"{order.Id}: {string.Join(' ', order.Lines.Select(line => line.Id).Order())}").ToList(),
            ("IsomerAce, not together", apart.OrderBy(order => order.Id)
                .Select(order => $"{order.Id}: {string.Join(' ', order.Lines.Select(line => line.Id).Order())}").ToList()));
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _command.Dispose();
        _entityFramework.Dispose();
        _connection.Dispose();
    }

    private void Run(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [Benchmark(Baseline = true, Description = "Hand-written, rows together")]
    public List<FoldOrder> HandWritten()
    {
        using SqliteDataReader reader = _command.ExecuteReader();
        List<FoldOrder> orders = [];
        FoldOrder? order = null;

        while (reader.Read())
        {
            int id = reader.GetInt32(0);

            if (order == null || order.Id != id)
            {
                order = new FoldOrder { Id = id, Customer = reader.GetString(1) };
                orders.Add(order);
            }

            if (!reader.IsDBNull(2))
            {
                order.Lines.Add(new FoldLine
                {
                    Id = reader.GetInt32(2),
                    OrderId = reader.GetInt32(3),
                    Product = reader.GetString(4),
                    Quantity = reader.GetInt32(5),
                });
            }
        }

        return orders;
    }

    [Benchmark(Description = "Dapper")]
    public List<FoldOrder> Dapper()
    {
        Dictionary<int, FoldOrder> orders = [];

        SqlMapper.Query<FoldOrder, FoldLine, FoldOrder>(_connection, DapperSql, (order, line) =>
        {
            if (!orders.TryGetValue(order.Id, out FoldOrder? known))
            {
                orders.Add(order.Id, known = order);
            }

            if (line != null)
            {
                known.Lines.Add(line);
            }

            return known;
        }, splitOn: "Id");

        return [.. orders.Values];
    }

    [Benchmark(Description = "EF Core, Include")]
    public List<FoldOrder> EntityFramework()
        => [.. _entityFramework.Orders.AsNoTracking().Include(order => order.Lines.OrderBy(line => line.Id)).OrderBy(order => order.Id)];

    [Benchmark(Description = "IsomerAce")]
    public List<FoldOrder> IsomerAce() => DbConnectionExtensions.Query<FoldOrder>(_connection, Sql);

    [Benchmark(Description = "IsomerAce, rows not together")]
    public List<FoldOrder> IsomerAceNotTogether() => DbConnectionExtensions.Query<FoldOrder>(_connection, SqlNotTogether);
}
