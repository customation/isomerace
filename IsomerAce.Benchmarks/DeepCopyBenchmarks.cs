using System.Text.Json;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Attributes;
using Force.DeepCloner;
using Mapster;

namespace IsomerAce.Benchmarks;

public class DeepAddress
{
    public string? City { get; set; }
    public string? Street { get; set; }
}

public class DeepLine
{
    public string? Product { get; set; }
    public int Quantity { get; set; }
    public decimal Price { get; set; }
}

public class DeepOrder
{
    public int Id { get; set; }
    public string? Customer { get; set; }
    public DateTime Placed { get; set; }
    public DeepAddress? Address { get; set; }
    public List<DeepLine> Lines { get; set; } = [];
}

public class DeepCatalog
{
    public string? Name { get; set; }
    public Dictionary<string, DeepLine> Items { get; set; } = [];
}

/// <summary>
/// Copies of a whole graph: one order with an address and five lines, a list of 1,000 such
/// orders, a team whose five members point back at it, and a catalog with a dictionary of 100
/// entries. Each copy is checked to equal the original and to share no object with it.
/// </summary>
[MemoryDiagnoser]
public class DeepCopyBenchmarks
{
    private static readonly JsonSerializerOptions Preserving = new() { ReferenceHandler = ReferenceHandler.Preserve };

    private readonly DeepOrder _order = MakeOrder(1);
    private readonly List<DeepOrder> _orders = [.. Enumerable.Range(1, 1000).Select(MakeOrder)];
    private readonly Team _team = new() { Name = "Engine" };
    private readonly DeepCatalog _catalog = new()
    {
        Name = "Catalog",
        Items = Enumerable.Range(1, 100).ToDictionary(i => "Item " + i, i => new DeepLine { Product = "Product " + i, Quantity = i, Price = i * 1.5m }),
    };

    public DeepCopyBenchmarks()
    {
        _team.Members.AddRange(Enumerable.Range(1, 5).Select(i => new Member { Name = "Member " + i, Team = _team }));
    }

    private static DeepOrder MakeOrder(int id) => new()
    {
        Id = id,
        Customer = "Customer " + id,
        Placed = new DateTime(2026, 12, 15),
        Address = new DeepAddress { City = "Oslo", Street = "Street " + id },
        Lines = [.. Enumerable.Range(1, 5).Select(i => new DeepLine { Product = "Product " + i, Quantity = i, Price = i * 1.5m })],
    };

    [GlobalSetup]
    public void Setup()
    {
        TypeAdapterConfig<Team, Team>.NewConfig().PreserveReference(true);
        TypeAdapterConfig<Member, Member>.NewConfig().PreserveReference(true);

        Check.Same(_order,
            ("IsomerAce", OrderIsomerAce()), ("DeepCloner", OrderDeepCloner()), ("Mapster", OrderMapster()), ("JsonSerializer", OrderJson()));
        Check.Same(OrderHandWritten(),
            ("IsomerAce", OrderIsomerAce()), ("DeepCloner", OrderDeepCloner()), ("Mapster", OrderMapster()), ("JsonSerializer", OrderJson()));

        Check.Same(_orders,
            ("IsomerAce", OrdersIsomerAce()), ("DeepCloner", OrdersDeepCloner()), ("Mapster", OrdersMapster()), ("JsonSerializer", OrdersJson()));
        Check.Same(OrdersHandWritten(),
            ("IsomerAce", OrdersIsomerAce()), ("DeepCloner", OrdersDeepCloner()), ("Mapster", OrdersMapster()), ("JsonSerializer", OrdersJson()));

        Check.Same(Describe(_team),
            ("hand-written", Describe(TeamHandWritten())), ("IsomerAce", Describe(TeamIsomerAce())), ("DeepCloner", Describe(TeamDeepCloner())),
            ("Mapster", Describe(TeamMapster())), ("JsonSerializer", Describe(TeamJson())));

        Check.Same(_catalog,
            ("hand-written", CatalogHandWritten()), ("IsomerAce", CatalogIsomerAce()), ("DeepCloner", CatalogDeepCloner()),
            ("Mapster", CatalogMapster()), ("JsonSerializer", CatalogJson()));

        // Nothing that can change is shared with the original.
        foreach ((string library, DeepOrder copy) in new[]
        {
            ("hand-written", OrderHandWritten()), ("IsomerAce", OrderIsomerAce()), ("DeepCloner", OrderDeepCloner()),
            ("Mapster", OrderMapster()), ("JsonSerializer", OrderJson()),
        })
        {
            Disjoint(library, copy, _order);
        }

        foreach ((string library, List<DeepOrder> copy) in new[]
        {
            ("hand-written", OrdersHandWritten()), ("IsomerAce", OrdersIsomerAce()), ("DeepCloner", OrdersDeepCloner()),
            ("Mapster", OrdersMapster()), ("JsonSerializer", OrdersJson()),
        })
        {
            if (ReferenceEquals(copy, _orders) || copy.Count != _orders.Count)
            {
                throw new InvalidOperationException($"{library} shares the list.");
            }

            for (int i = 0; i < copy.Count; i++)
            {
                Disjoint(library, copy[i], _orders[i]);
            }
        }

        foreach ((string library, Team copy) in new[]
        {
            ("hand-written", TeamHandWritten()), ("IsomerAce", TeamIsomerAce()), ("DeepCloner", TeamDeepCloner()),
            ("Mapster", TeamMapster()), ("JsonSerializer", TeamJson()),
        })
        {
            if (ReferenceEquals(copy, _team) || ReferenceEquals(copy.Members, _team.Members)
                || copy.Members.Any(member => _team.Members.Contains(member)))
            {
                throw new InvalidOperationException($"{library} shares an object of the team.");
            }
        }

        foreach ((string library, DeepCatalog copy) in new[]
        {
            ("hand-written", CatalogHandWritten()), ("IsomerAce", CatalogIsomerAce()), ("DeepCloner", CatalogDeepCloner()),
            ("Mapster", CatalogMapster()), ("JsonSerializer", CatalogJson()),
        })
        {
            if (ReferenceEquals(copy, _catalog) || ReferenceEquals(copy.Items, _catalog.Items)
                || copy.Items.Any(pair => ReferenceEquals(pair.Value, _catalog.Items[pair.Key])))
            {
                throw new InvalidOperationException($"{library} shares an object of the catalog.");
            }
        }
    }

    /// <summary>A team as text: its name, its members' names, and whether each member points back at this very team.</summary>
    private static string Describe(Team team)
        => $"{team.Name}: {string.Join(", ", team.Members.Select(member => $"{member.Name} {ReferenceEquals(member.Team, team)}"))}";

    private static void Disjoint(string library, DeepOrder copy, DeepOrder original)
    {
        if (ReferenceEquals(copy, original) || ReferenceEquals(copy.Address, original.Address) || ReferenceEquals(copy.Lines, original.Lines)
            || copy.Lines.Any(line => original.Lines.Contains(line)))
        {
            throw new InvalidOperationException($"{library} shares an object of the order.");
        }
    }

    [Benchmark(Description = "Order: hand-written")]
    public DeepOrder OrderHandWritten() => CopyOrder(_order);

    [Benchmark(Description = "Order: IsomerAce")]
    public DeepOrder OrderIsomerAce() => Mapper<DeepOrder>.DeepCopy(_order);

    [Benchmark(Description = "Order: DeepCloner")]
    public DeepOrder OrderDeepCloner() => _order.DeepClone();

    [Benchmark(Description = "Order: Mapster")]
    public DeepOrder OrderMapster() => _order.Adapt<DeepOrder>();

    [Benchmark(Description = "Order: JsonSerializer")]
    public DeepOrder OrderJson() => JsonSerializer.Deserialize<DeepOrder>(JsonSerializer.Serialize(_order))!;

    [Benchmark(Description = "1,000 orders: hand-written")]
    public List<DeepOrder> OrdersHandWritten()
    {
        List<DeepOrder> copy = new(_orders.Count);

        foreach (DeepOrder order in _orders)
        {
            copy.Add(CopyOrder(order));
        }

        return copy;
    }

    [Benchmark(Description = "1,000 orders: IsomerAce")]
    public List<DeepOrder> OrdersIsomerAce() => Mapper<List<DeepOrder>>.DeepCopy(_orders);

    [Benchmark(Description = "1,000 orders: DeepCloner")]
    public List<DeepOrder> OrdersDeepCloner() => _orders.DeepClone();

    [Benchmark(Description = "1,000 orders: Mapster")]
    public List<DeepOrder> OrdersMapster() => _orders.Adapt<List<DeepOrder>>();

    [Benchmark(Description = "1,000 orders: JsonSerializer")]
    public List<DeepOrder> OrdersJson() => JsonSerializer.Deserialize<List<DeepOrder>>(JsonSerializer.Serialize(_orders))!;

    [Benchmark(Description = "Cycle: hand-written")]
    public Team TeamHandWritten()
    {
        Team team = new() { Name = _team.Name, Members = new List<Member>(_team.Members.Count) };

        foreach (Member member in _team.Members)
        {
            team.Members.Add(new Member { Name = member.Name, Team = team });
        }

        return team;
    }

    [Benchmark(Description = "Cycle: IsomerAce")]
    public Team TeamIsomerAce() => Mapper<Team>.DeepCopy(_team);

    [Benchmark(Description = "Cycle: DeepCloner")]
    public Team TeamDeepCloner() => _team.DeepClone();

    [Benchmark(Description = "Cycle: Mapster")]
    public Team TeamMapster() => _team.Adapt<Team>();

    [Benchmark(Description = "Cycle: JsonSerializer")]
    public Team TeamJson() => JsonSerializer.Deserialize<Team>(JsonSerializer.Serialize(_team, Preserving), Preserving)!;

    [Benchmark(Description = "Dictionary of 100: hand-written")]
    public DeepCatalog CatalogHandWritten()
    {
        Dictionary<string, DeepLine> items = new(_catalog.Items.Count);

        foreach (KeyValuePair<string, DeepLine> pair in _catalog.Items)
        {
            items.Add(pair.Key, CopyLine(pair.Value));
        }

        return new DeepCatalog { Name = _catalog.Name, Items = items };
    }

    [Benchmark(Description = "Dictionary of 100: IsomerAce")]
    public DeepCatalog CatalogIsomerAce() => Mapper<DeepCatalog>.DeepCopy(_catalog);

    [Benchmark(Description = "Dictionary of 100: DeepCloner")]
    public DeepCatalog CatalogDeepCloner() => _catalog.DeepClone();

    [Benchmark(Description = "Dictionary of 100: Mapster")]
    public DeepCatalog CatalogMapster() => _catalog.Adapt<DeepCatalog>();

    [Benchmark(Description = "Dictionary of 100: JsonSerializer")]
    public DeepCatalog CatalogJson() => JsonSerializer.Deserialize<DeepCatalog>(JsonSerializer.Serialize(_catalog))!;

    private static DeepLine CopyLine(DeepLine line) => new() { Product = line.Product, Quantity = line.Quantity, Price = line.Price };

    private static DeepOrder CopyOrder(DeepOrder order)
    {
        List<DeepLine> lines = new(order.Lines.Count);

        foreach (DeepLine line in order.Lines)
        {
            lines.Add(CopyLine(line));
        }

        return new DeepOrder
        {
            Id = order.Id,
            Customer = order.Customer,
            Placed = order.Placed,
            Address = new DeepAddress { City = order.Address!.City, Street = order.Address.Street },
            Lines = lines,
        };
    }
}
