using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Customation.IsomerAce.Data;
using System.Data;
using System.Data.Common;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// The paths through <see cref="Mapper{TTarget}"/>, one category each. For
/// objects the baseline is the form that names both types, which the
/// inferred form must not cost more than.
/// </summary>
[MemoryDiagnoser]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class MapperBenchmarks
{
    private const int Items = 1000;

    private readonly Person _person = new()
    {
        Id = 1, FirstName = "Ada", LastName = "Lovelace", Email = "ada@example.com", Born = new DateTime(1815, 12, 10),
        Balance = 12.5m, Score = 7, Active = true, Reference = Guid.NewGuid(), Visits = 42,
    };

    private object _personAsObject = null!;
    private Invoice _invoice = null!;
    private List<Person> _people = null!;
    private PersonDto _existing = null!;
    private readonly Post _existingPost = new();
    private DataTable _table = null!;
    private List<DataRow> _rowList = null!;
    private DataRow _row = null!;
    private DbDataReader _reader = null!;
    private PostDataReader _postReader = null!;
    private Func<DbDataReader, Post> _mapperFor = null!;

    [GlobalSetup]
    public void Setup()
    {
        _personAsObject = _person;
        _invoice = new Invoice
        {
            Id = 1,
            Issued = new DateTime(2026, 12, 15),
            Customer = _person,
            Lines = [.. Enumerable.Range(1, 5).Select(i => new InvoiceLine { Product = "Product " + i, Quantity = i, Price = i * 1.5m })],
        };
        _people = [.. Enumerable.Range(0, Items).Select(i => new Person
        {
            Id = i, FirstName = "First " + i, LastName = "Last " + i, Email = i + "@example.com", Born = new DateTime(1900, 1, 1).AddDays(i),
            Balance = i * 0.25m, Score = i % 3 == 0 ? null : i, Active = i % 2 == 0, Reference = Guid.NewGuid(), Visits = i * 10L,
        })];
        _existing = new PersonDto();

        _postReader = new PostDataReader(Items);
        _reader = _postReader;
        _table = BuildTable(_postReader);
        _rowList = [.. _table.Rows.Cast<DataRow>()];
        _row = _table.Rows[Items / 2];
        _postReader.Reset();
        _mapperFor = Mapper<Post>.For(_reader);

        Check.Same(FlatTyped(), ("inferred", FlatInferred()), ("run-time type", FlatRuntime()));
        Check.Same(InvoiceTyped(), ("inferred", InvoiceInferred()));
        Check.Same(List1000Typed(), ("inferred", List1000Inferred()));
        Check.Same(FillTyped(), ("inferred", FillInferred()));
        Check.Same(Reader1000(), ("table", DataTable1000()), ("list of rows", RowList1000()),
            ("For", ReaderPerRowFor()), ("Map per row", ReaderPerRowMap()));
        Check.Same(DataTable1000()[Items / 2], ("row", DataRow()));
    }

    private static DataTable BuildTable(DbDataReader reader)
    {
        DataTable table = new();

        for (int i = 0; i < reader.FieldCount; i++)
        {
            table.Columns.Add(reader.GetName(i), reader.GetFieldType(i));
        }

        object[] values = new object[reader.FieldCount];
        while (reader.Read())
        {
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = reader.GetValue(i);
            }

            table.Rows.Add(values);
        }

        return table;
    }

    [BenchmarkCategory("Flat")]
    [Benchmark(Baseline = true, Description = "Flat: Mapper<,>")]
    public PersonDto FlatTyped() => Mapper<Person, PersonDto>.Map(_person);

    [BenchmarkCategory("Flat")]
    [Benchmark(Description = "Flat: Mapper<>")]
    public PersonDto FlatInferred() => Mapper<PersonDto>.Map(_person);

    [BenchmarkCategory("Flat")]
    [Benchmark(Description = "Flat: Mapper<>, run-time type")]
    public PersonDto FlatRuntime() => Mapper<PersonDto>.Map(_personAsObject);

    [BenchmarkCategory("Invoice")]
    [Benchmark(Baseline = true, Description = "Invoice: Mapper<,>")]
    public InvoiceDto InvoiceTyped() => Mapper<Invoice, InvoiceDto>.Map(_invoice);

    [BenchmarkCategory("Invoice")]
    [Benchmark(Description = "Invoice: Mapper<>")]
    public InvoiceDto InvoiceInferred() => Mapper<InvoiceDto>.Map(_invoice);

    [BenchmarkCategory("List1000")]
    [Benchmark(Baseline = true, Description = "List1000: Mapper<,>")]
    public List<PersonDto> List1000Typed() => Mapper<Person, PersonDto>.MapAll(_people);

    [BenchmarkCategory("List1000")]
    [Benchmark(Description = "List1000: Mapper<>")]
    public List<PersonDto> List1000Inferred() => Mapper<PersonDto>.MapAll(_people);

    [BenchmarkCategory("Fill")]
    [Benchmark(Baseline = true, Description = "Fill: Mapper<,>")]
    public PersonDto FillTyped() => Mapper<Person, PersonDto>.Map(_person, _existing);

    [BenchmarkCategory("Fill")]
    [Benchmark(Description = "Fill: Mapper<>")]
    public PersonDto FillInferred() => Mapper<PersonDto>.Map(_person, _existing);

    [BenchmarkCategory("Fill")]
    [Benchmark(Description = "Fill: Mapper<> from a DataRow")]
    public Post FillFromRow() => Mapper<Post>.Map(_row, _existingPost);

    [BenchmarkCategory("DataRow")]
    [Benchmark(Description = "DataRow")]
    public Post DataRow() => Mapper<Post>.Map(_row);

    [BenchmarkCategory("Rows1000")]
    [Benchmark(Baseline = true, Description = "Rows1000: DataTable")]
    public List<Post> DataTable1000() => Mapper<Post>.MapAll(_table);

    [BenchmarkCategory("Rows1000")]
    [Benchmark(Description = "Rows1000: List<DataRow>")]
    public List<Post> RowList1000() => Mapper<Post>.MapAll(_rowList);

    [BenchmarkCategory("Rows1000")]
    [Benchmark(Description = "Rows1000: reader, MapAll")]
    public List<Post> Reader1000()
    {
        _postReader.Reset();
        return Mapper<Post>.MapAll(_reader);
    }

    [BenchmarkCategory("Rows1000")]
    [Benchmark(Description = "Rows1000: reader, For once")]
    public List<Post> ReaderPerRowFor()
    {
        _postReader.Reset();
        DbDataReader reader = _reader;
        Func<DbDataReader, Post> map = _mapperFor;
        List<Post> list = [];

        while (reader.Read())
        {
            list.Add(map(reader));
        }

        return list;
    }

    [BenchmarkCategory("Rows1000")]
    [Benchmark(Description = "Rows1000: reader, Map per row")]
    public List<Post> ReaderPerRowMap()
    {
        _postReader.Reset();
        DbDataReader reader = _reader;
        List<Post> list = [];

        while (reader.Read())
        {
            list.Add(Mapper<Post>.Map(reader));
        }

        return list;
    }
}
