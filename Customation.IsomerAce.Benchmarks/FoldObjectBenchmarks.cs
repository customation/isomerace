using BenchmarkDotNet.Attributes;

namespace Customation.IsomerAce.Benchmarks;

public sealed record FoldRow(int Id, string Customer, int? LinesId, int? LinesOrderId, string? LinesProduct, int? LinesQuantity);

/// <summary>
/// 1,000 flat items in memory, five lines per order, folded into orders that
/// each hold their lines: as flat objects and as dictionaries.
/// </summary>
/// <remarks>
/// The hand-written loop relies on the items of an order coming together.
/// The LINQ query is what one would write without a library: group by the
/// order's id, then build each order from its group.
/// </remarks>
[MemoryDiagnoser]
public class FoldObjectBenchmarks
{
    private List<FoldRow> _rows = null!;
    private List<Dictionary<string, object?>> _dictionaries = null!;

    [GlobalSetup]
    public void Setup()
    {
        _rows = [];

        for (int line = 1; line <= 1000; line++)
        {
            int order = (line + 4) / 5;
            _rows.Add(new FoldRow(order, $"Customer {order}", line, order, $"Product {line % 97}", 1 + line % 7));
        }

        _dictionaries =
        [
            .. _rows.Select(row => new Dictionary<string, object?>
            {
                ["Id"] = row.Id,
                ["Customer"] = row.Customer,
                ["LinesId"] = row.LinesId,
                ["LinesOrderId"] = row.LinesOrderId,
                ["LinesProduct"] = row.LinesProduct,
                ["LinesQuantity"] = row.LinesQuantity,
            }),
        ];

        Check.Same(
            HandWritten(),
            ("LINQ", Linq()),
            ("IsomerAce", IsomerAce()),
            ("Hand-written, dictionaries", HandWrittenDictionaries()),
            ("IsomerAce, dictionaries", IsomerAceDictionaries()));
    }

    [Benchmark(Baseline = true, Description = "Hand-written, items together")]
    public List<FoldOrder> HandWritten()
    {
        List<FoldOrder> orders = [];
        FoldOrder? order = null;

        foreach (FoldRow row in _rows)
        {
            if (order == null || order.Id != row.Id)
            {
                order = new FoldOrder { Id = row.Id, Customer = row.Customer };
                orders.Add(order);
            }

            if (row.LinesId is int id)
            {
                order.Lines.Add(new FoldLine
                {
                    Id = id,
                    OrderId = row.LinesOrderId!.Value,
                    Product = row.LinesProduct!,
                    Quantity = row.LinesQuantity!.Value,
                });
            }
        }

        return orders;
    }

    [Benchmark(Description = "LINQ GroupBy")]
    public List<FoldOrder> Linq()
        =>
        [
            .. _rows.GroupBy(row => row.Id).Select(group => new FoldOrder
            {
                Id = group.Key,
                Customer = group.First().Customer,
                Lines =
                [
                    .. group.Where(row => row.LinesId != null).Select(row => new FoldLine
                    {
                        Id = row.LinesId!.Value,
                        OrderId = row.LinesOrderId!.Value,
                        Product = row.LinesProduct!,
                        Quantity = row.LinesQuantity!.Value,
                    }),
                ],
            }),
        ];

    [Benchmark(Description = "IsomerAce")]
    public List<FoldOrder> IsomerAce() => Mapper<FoldOrder>.MapAll(_rows);

    [Benchmark(Description = "Hand-written, dictionaries together")]
    public List<FoldOrder> HandWrittenDictionaries()
    {
        List<FoldOrder> orders = [];
        FoldOrder? order = null;

        foreach (Dictionary<string, object?> row in _dictionaries)
        {
            int orderId = (int)row["Id"]!;

            if (order == null || order.Id != orderId)
            {
                order = new FoldOrder { Id = orderId, Customer = (string)row["Customer"]! };
                orders.Add(order);
            }

            if (row["LinesId"] is int id)
            {
                order.Lines.Add(new FoldLine
                {
                    Id = id,
                    OrderId = (int)row["LinesOrderId"]!,
                    Product = (string)row["LinesProduct"]!,
                    Quantity = (int)row["LinesQuantity"]!,
                });
            }
        }

        return orders;
    }

    [Benchmark(Description = "IsomerAce, dictionaries")]
    public List<FoldOrder> IsomerAceDictionaries() => Mapper<FoldOrder>.MapAll(_dictionaries);
}
