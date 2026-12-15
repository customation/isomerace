using AutoMapper;
using BenchmarkDotNet.Attributes;
using Mapster;

namespace Customation.IsomerAce.Benchmarks;

public abstract class Shape
{
    public string? Name { get; set; }
}

public class Circle : Shape
{
    public double Radius { get; set; }
}

public class Square : Shape
{
    public double Side { get; set; }
}

public abstract class ShapeDto
{
    public string? Name { get; set; }
}

public class CircleDto : ShapeDto
{
    public double Radius { get; set; }
}

public class SquareDto : ShapeDto
{
    public double Side { get; set; }
}

public class Team
{
    public string? Name { get; set; }
    public List<Member> Members { get; set; } = [];
}

public class Member
{
    public string? Name { get; set; }
    public Team? Team { get; set; }
}

public class TeamDto
{
    public string? Name { get; set; }
    public List<MemberDto>? Members { get; set; }
}

public class MemberDto
{
    public string? Name { get; set; }
    public TeamDto? Team { get; set; }
}

/// <summary>
/// Object graphs: an invoice built back from its flattened form, a list of
/// six shapes of two derived classes, and a team whose five members point
/// back at it.
/// </summary>
[MemoryDiagnoser]
public class ObjectGraphBenchmarks
{
    private readonly IMapper _autoMapper = new MapperConfiguration(configuration =>
    {
        configuration.CreateMap<Invoice, InvoiceDto>().ReverseMap();
        configuration.CreateMap<InvoiceLine, InvoiceLineDto>().ReverseMap();
        configuration.CreateMap<Shape, ShapeDto>().Include<Circle, CircleDto>().Include<Square, SquareDto>();
        configuration.CreateMap<Circle, CircleDto>();
        configuration.CreateMap<Square, SquareDto>();
        configuration.CreateMap<Team, TeamDto>().PreserveReferences();
        configuration.CreateMap<Member, MemberDto>().PreserveReferences();
    }).CreateMapper();

    private readonly InvoiceDto _flat = new()
    {
        Id = 1,
        Issued = new DateTime(2026, 12, 15),
        CustomerFirstName = "Ada",
        CustomerEmail = "ada@example.com",
        Lines = [.. Enumerable.Range(1, 5).Select(i => new InvoiceLineDto { Product = "Product " + i, Quantity = i, Price = i * 1.5m })],
    };

    private readonly List<Shape> _shapes =
    [
        .. Enumerable.Range(1, 6).Select(i => i % 2 == 0
            ? (Shape)new Circle { Name = "Circle " + i, Radius = i }
            : new Square { Name = "Square " + i, Side = i }),
    ];

    private readonly Team _team = new() { Name = "Engine" };

    public ObjectGraphBenchmarks()
    {
        _team.Members.AddRange(Enumerable.Range(1, 5).Select(i => new Member { Name = "Member " + i, Team = _team }));
    }

    [GlobalSetup]
    public void Setup()
    {
        Mapper<Shape, ShapeDto>.Configure(map => map.Derived<Circle, CircleDto>().Derived<Square, SquareDto>());
        Mapper<Team, TeamDto>.Configure(map => map.PreserveReferences());

        TypeAdapterConfig<InvoiceDto, Invoice>.NewConfig().Unflattening(true);
        TypeAdapterConfig<Shape, ShapeDto>.NewConfig().Include<Circle, CircleDto>().Include<Square, SquareDto>();
        TypeAdapterConfig<Team, TeamDto>.NewConfig().PreserveReference(true);
        TypeAdapterConfig<Member, MemberDto>.NewConfig().PreserveReference(true);

        Check.Same(UnflattenHandWritten(),
            ("AutoMapper", UnflattenAutoMapper()), ("Mapster", UnflattenMapster()),
            ("Mapperly", UnflattenMapperly()), ("IsomerAce", UnflattenIsomerAce()));

        Check.Same(DerivedHandWritten(),
            ("AutoMapper", DerivedAutoMapper()), ("Mapster", DerivedMapster()),
            ("Mapperly", DerivedMapperly()), ("IsomerAce", DerivedIsomerAce()));

        Check.Same(Cycle(CycleHandWritten()),
            ("AutoMapper", Cycle(CycleAutoMapper())), ("Mapster", Cycle(CycleMapster())),
            ("Mapperly", Cycle(CycleMapperly())), ("IsomerAce", Cycle(CycleIsomerAce())));

        // A team as text: its name, its members' names, and whether each member points back at this very team.
        static string Cycle(TeamDto team)
            => $"{team.Name}: {string.Join(", ", team.Members!.Select(member => $"{member.Name} {ReferenceEquals(member.Team, team)}"))}";
    }

    [Benchmark(Description = "Unflatten: hand-written")]
    public Invoice UnflattenHandWritten()
    {
        InvoiceDto flat = _flat;
        List<InvoiceLine> lines = new(flat.Lines!.Count);

        foreach (InvoiceLineDto line in flat.Lines)
        {
            lines.Add(new InvoiceLine { Product = line.Product, Quantity = line.Quantity, Price = line.Price });
        }

        return new Invoice
        {
            Id = flat.Id,
            Issued = flat.Issued,
            Customer = new Person { FirstName = flat.CustomerFirstName, Email = flat.CustomerEmail },
            Lines = lines,
        };
    }

    [Benchmark(Description = "Unflatten: AutoMapper")]
    public Invoice UnflattenAutoMapper() => _autoMapper.Map<InvoiceDto, Invoice>(_flat);

    [Benchmark(Description = "Unflatten: Mapster")]
    public Invoice UnflattenMapster() => _flat.Adapt<InvoiceDto, Invoice>();

    [Benchmark(Description = "Unflatten: Mapperly")]
    public Invoice UnflattenMapperly() => MapperlyMaps.FromDto(_flat);

    [Benchmark(Description = "Unflatten: IsomerAce")]
    public Invoice UnflattenIsomerAce() => Mapper<InvoiceDto, Invoice>.Map(_flat);

    [Benchmark(Description = "Derived: hand-written")]
    public List<ShapeDto> DerivedHandWritten()
    {
        List<ShapeDto> result = new(_shapes.Count);

        foreach (Shape shape in _shapes)
        {
            result.Add(shape switch
            {
                Circle circle => new CircleDto { Name = circle.Name, Radius = circle.Radius },
                Square square => new SquareDto { Name = square.Name, Side = square.Side },
                _ => throw new InvalidOperationException(),
            });
        }

        return result;
    }

    [Benchmark(Description = "Derived: AutoMapper")]
    public List<ShapeDto> DerivedAutoMapper() => _autoMapper.Map<List<Shape>, List<ShapeDto>>(_shapes);

    [Benchmark(Description = "Derived: Mapster")]
    public List<ShapeDto> DerivedMapster() => _shapes.Adapt<List<Shape>, List<ShapeDto>>();

    [Benchmark(Description = "Derived: Mapperly")]
    public List<ShapeDto> DerivedMapperly() => MapperlyMaps.ToDtos(_shapes);

    [Benchmark(Description = "Derived: IsomerAce")]
    public List<ShapeDto> DerivedIsomerAce() => Mapper<Shape, ShapeDto>.MapAll(_shapes);

    [Benchmark(Description = "Cycle: hand-written")]
    public TeamDto CycleHandWritten()
    {
        TeamDto team = new() { Name = _team.Name, Members = new List<MemberDto>(_team.Members.Count) };

        foreach (Member member in _team.Members)
        {
            team.Members.Add(new MemberDto { Name = member.Name, Team = team });
        }

        return team;
    }

    [Benchmark(Description = "Cycle: AutoMapper")]
    public TeamDto CycleAutoMapper() => _autoMapper.Map<Team, TeamDto>(_team);

    [Benchmark(Description = "Cycle: Mapster")]
    public TeamDto CycleMapster() => _team.Adapt<Team, TeamDto>();

    [Benchmark(Description = "Cycle: Mapperly")]
    public TeamDto CycleMapperly() => MapperlyCycleMaps.ToDto(_team);

    [Benchmark(Description = "Cycle: IsomerAce")]
    public TeamDto CycleIsomerAce() => Mapper<Team, TeamDto>.Map(_team);
}
