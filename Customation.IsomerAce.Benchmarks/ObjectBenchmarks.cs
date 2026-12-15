using AutoMapper;
using BenchmarkDotNet.Attributes;
using Mapster;

namespace Customation.IsomerAce.Benchmarks;

public class Person
{
    public int Id { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public DateTime Born { get; set; }
    public decimal Balance { get; set; }
    public int? Score { get; set; }
    public bool Active { get; set; }
    public Guid Reference { get; set; }
    public long Visits { get; set; }
}

public class PersonDto
{
    public int Id { get; set; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string? Email { get; set; }
    public DateTime Born { get; set; }
    public decimal Balance { get; set; }
    public int? Score { get; set; }
    public bool Active { get; set; }
    public Guid Reference { get; set; }
    public long Visits { get; set; }
}

public class Invoice
{
    public int Id { get; set; }
    public DateTime Issued { get; set; }
    public Person? Customer { get; set; }
    public List<InvoiceLine> Lines { get; set; } = [];
}

public class InvoiceLine
{
    public string? Product { get; set; }
    public int Quantity { get; set; }
    public decimal Price { get; set; }
}

public class InvoiceDto
{
    public int Id { get; set; }
    public DateTime Issued { get; set; }
    public string? CustomerFirstName { get; set; }
    public string? CustomerEmail { get; set; }
    public List<InvoiceLineDto>? Lines { get; set; }
}

public class InvoiceLineDto
{
    public string? Product { get; set; }
    public int Quantity { get; set; }
    public decimal Price { get; set; }
}

/// <summary>
/// Object to object: a flat object of ten members, and an invoice with a
/// flattened customer and five lines.
/// </summary>
[MemoryDiagnoser]
public class ObjectBenchmarks
{
    private readonly IMapper _autoMapper = new MapperConfiguration(configuration =>
    {
        configuration.CreateMap<Person, PersonDto>();
        configuration.CreateMap<Invoice, InvoiceDto>();
        configuration.CreateMap<InvoiceLine, InvoiceLineDto>();
    }).CreateMapper();

    private readonly Person _person = new()
    {
        Id = 1, FirstName = "Ada", LastName = "Lovelace", Email = "ada@example.com", Born = new DateTime(1815, 12, 10),
        Balance = 12.5m, Score = 7, Active = true, Reference = Guid.NewGuid(), Visits = 42,
    };

    private readonly Invoice _invoice;

    public ObjectBenchmarks()
    {
        _invoice = new Invoice
        {
            Id = 1,
            Issued = new DateTime(2026, 12, 15),
            Customer = _person,
            Lines = [.. Enumerable.Range(1, 5).Select(i => new InvoiceLine { Product = "Product " + i, Quantity = i, Price = i * 1.5m })],
        };
    }

    [GlobalSetup]
    public void Setup()
    {
        Check.Same(FlatHandWritten(),
            ("AutoMapper", FlatAutoMapper()), ("AutoMapper, runtime type", FlatAutoMapperRuntime()),
            ("Mapster", FlatMapster()), ("Mapperly", FlatMapperly()),
            ("IsomerAce", FlatIsomerAce()), ("IsomerAce, runtime type", FlatIsomerAceRuntime()));

        Check.Same(InvoiceHandWritten(),
            ("AutoMapper", InvoiceAutoMapper()), ("Mapster", InvoiceMapster()),
            ("Mapperly", InvoiceMapperly()), ("IsomerAce", InvoiceIsomerAce()));
    }

    [Benchmark(Description = "Flat: hand-written")]
    public PersonDto FlatHandWritten() => new()
    {
        Id = _person.Id,
        FirstName = _person.FirstName,
        LastName = _person.LastName,
        Email = _person.Email,
        Born = _person.Born,
        Balance = _person.Balance,
        Score = _person.Score,
        Active = _person.Active,
        Reference = _person.Reference,
        Visits = _person.Visits,
    };

    [Benchmark(Description = "Flat: AutoMapper")]
    public PersonDto FlatAutoMapper() => _autoMapper.Map<Person, PersonDto>(_person);

    [Benchmark(Description = "Flat: Mapster")]
    public PersonDto FlatMapster() => _person.Adapt<Person, PersonDto>();

    [Benchmark(Description = "Flat: Mapperly")]
    public PersonDto FlatMapperly() => MapperlyMaps.ToDto(_person);

    [Benchmark(Description = "Flat: IsomerAce")]
    public PersonDto FlatIsomerAce() => Mapper<Person, PersonDto>.Map(_person);

    [Benchmark(Description = "Flat: AutoMapper, runtime type")]
    public PersonDto FlatAutoMapperRuntime() => _autoMapper.Map<PersonDto>(_person);

    [Benchmark(Description = "Flat: IsomerAce, runtime type")]
    public PersonDto FlatIsomerAceRuntime() => Mapper<PersonDto>.Map((object)_person);

    [Benchmark(Description = "Invoice: hand-written")]
    public InvoiceDto InvoiceHandWritten()
    {
        Invoice invoice = _invoice;
        List<InvoiceLineDto> lines = new(invoice.Lines.Count);

        foreach (InvoiceLine line in invoice.Lines)
        {
            lines.Add(new InvoiceLineDto { Product = line.Product, Quantity = line.Quantity, Price = line.Price });
        }

        return new InvoiceDto
        {
            Id = invoice.Id,
            Issued = invoice.Issued,
            CustomerFirstName = invoice.Customer?.FirstName,
            CustomerEmail = invoice.Customer?.Email,
            Lines = lines,
        };
    }

    [Benchmark(Description = "Invoice: AutoMapper")]
    public InvoiceDto InvoiceAutoMapper() => _autoMapper.Map<Invoice, InvoiceDto>(_invoice);

    [Benchmark(Description = "Invoice: Mapster")]
    public InvoiceDto InvoiceMapster() => _invoice.Adapt<Invoice, InvoiceDto>();

    [Benchmark(Description = "Invoice: Mapperly")]
    public InvoiceDto InvoiceMapperly() => MapperlyMaps.ToDto(_invoice);

    [Benchmark(Description = "Invoice: IsomerAce")]
    public InvoiceDto InvoiceIsomerAce() => Mapper<Invoice, InvoiceDto>.Map(_invoice);
}
