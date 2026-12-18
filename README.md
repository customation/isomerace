![IsomerAce: five atoms in a chain, and the same five arranged as a star](docs/images/logo.svg)

# IsomerAce

Maps data from one shape to another, close to the speed of hand-written
code: database rows to objects, objects to objects, dictionaries to objects.

- **One library** where you would otherwise take a micro-ORM and an object mapper.
- **Close to code written by hand**, in speed and in memory: each mapping is
  compiled on first use for the exact shapes involved. The
  [measurements](docs/measurements.md) say how close, case by case.
- **A join comes back as parents holding their children**, with no mapping
  code, also from a streamed query: each parent is handed out when its rows end.
- **A CSV file streams into a table**, or into objects, through the same
  compiled mappers.
- **JSON, read and written** on System.Text.Json: objects, lists and
  dictionaries from text or a stream, a large array one element at a time, and
  a query's reader straight to a response stream.
- **No dependencies** on .NET 8 and .NET 10. The .NET Standard build needs a few
  of Microsoft's own packages for what .NET Framework lacks.

## The name

An isomer is a molecule made of the same atoms as another, arranged
differently. An isomerase is the enzyme that turns one into the other: nothing
is added and nothing is lost. This library does that to data: the same values,
in the shape you want them.

The logo shows it with five atoms, first as a chain and then as a star.
A chemist would call the two pentane and neopentane. The name is said like
*isomerase*; the *Ace* is what it sets out to be at the job.

## Install

Runs on .NET 8 and later, and on .NET Framework 4.6.2 and later through the
.NET Standard 2.0 build (tested on 4.8). The package holds a build for .NET 8,
one for .NET 10 and one for .NET Standard 2.0, and a project gets the one for
its runtime. The package and the assemblies in it are signed by Customation AS.

Not on nuget.org yet. Until it is, the package is on the
[releases page](https://github.com/customation/isomerace/releases/latest):
download the `.nupkg` into a folder and name that folder as a package source.

```
dotnet nuget add source <folder> --name isomerace
dotnet add package IsomerAce
```

Once it is on nuget.org, the second line is all it takes.

## A first look

```csharp
using IsomerAce;
using IsomerAce.Data;

// Rows to objects. Parameters come from an object; a collection is expanded for "in".
List<Product> tools = connection.Query<Product>(
    "select * from Product where Kind = @kind and Id in @ids",
    new { kind = Kind.Tool, ids = new[] { 1, 2, 3 } });

// A join to parents with their children: one Order per order, each holding its lines.
List<Order> orders = connection.Query<Order>("""
    select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct, l.Quantity as LinesQuantity
    from Orders o left join Lines l on l.OrderId = o.Id
    """);

// Objects to objects, by member name; the lines are mapped along with their order.
OrderDto dto = Mapper<OrderDto>.Map(orders[0]);
List<OrderDto> dtos = Mapper<OrderDto>.MapAll(orders);

// A CSV file straight into a table, one row at a time; or as objects.
long written = connection.BulkInsert("Product", Csv.Read("products.csv"));
foreach (Product product in Csv.Read<Product>("products.csv")) { }

// Anything you already hold: a dictionary, a DataRow, a DataTable, a reader.
Person person = Mapper<Person>.Map(values);
List<Customer> customers = Mapper<Customer>.MapAll(reader);
```

Where the data is not rows, objects or dictionaries, write a source for it: a
class that says which values an item has and how each is read. The engine does
the conversions, nested objects, collections and folding, and compiles the
method. [Your own sources](docs/sources.md) has a fixed-width line and a JSON
element as examples.

The other way round, a target says how values are written to a writer of
yours: a `Utf8JsonWriter`, a line of a CSV file, a dictionary being built. The
engine reads the values from an object, a dictionary, a row, a table, a reader,
a CSV file or a source of your own, and compiles the method that makes the
calls. [Writing to targets](docs/targets.md) has a JSON, a CSV and a dictionary
target as examples.

JSON is both: a source and a target of the library's own, written on the same
public API.

```csharp
using IsomerAce.Json;

Order? order = Json.Read<Order>("""{"id":7,"customer":"Ada","lines":[{"product":"Anvil","quantity":2}]}""");

string text = Json.Text(order);   // {"Id":7,"Customer":"Ada",...}

// A query's rows straight to a response stream, without holding them.
await Json.WriteAllAsync(reader, response.Body, cancellationToken);
```

[JSON](docs/json.md) has the rules, and where the text differs from
`JsonSerializer`'s.

No configuration is needed for any of this. Names match by member name,
ignoring case and underscores, and values are converted where types differ.
The database layer is in the namespace `IsomerAce.Data`;
everything else is in `IsomerAce`.

## What it does

| | |
|---|---|
| [Queries](docs/queries.md) | `Query`, `QueryFirst`, `QuerySingle`, `Execute`, `ExecuteScalar`, `QueryMultiple`, unbuffered and async forms, parameters, stored procedures, table-valued parameters |
| [What a row can become](docs/rows.md) | Classes, records, structs, tuples, single values, dictionaries, `dynamic`; nested objects from prefixed columns; conversions |
| [CSV files and bulk insert](docs/csv.md) | A CSV file as a reader or as objects, streamed; rows, objects or a file written to a table with `SqlBulkCopy`, PostgreSQL `COPY` or a prepared insert |
| [Folding](docs/folding.md) | A join into parents with their children, from rows, flat objects or dictionaries: keys, collections inside and beside each other, any order; folding a streamed query or file as it comes |
| [`Mapper<T>`](docs/mapper.md) | One front for objects, dictionaries, rows, tables and readers; filling an existing object; copying |
| [Objects to objects](docs/objects.md) | Flattening and its reverse, collections, derived classes, graphs with cycles, checks for unmapped members, projections inside a LINQ query |
| [Measurements](docs/measurements.md) | Against hand-written code, Dapper, EF Core, linq2db, RepoDb, PetaPoco, AutoMapper, Mapster and Mapperly |
| [JSON](docs/json.md) | `Json.Read`, `ReadAll` and a large array streamed one element at a time; `Json.Text`, `WriteAll` and `WriteAllAsync` for a reader or an async sequence; names, enums, dictionaries, `JsonElement` members, options, and what differs from `JsonSerializer` |
| [Your own sources](docs/sources.md) | A `Source<TItem>` of your own for lines of text, JSON or any other item: values by name or probed per item, conversions, failures, folding and streaming, registration with `MapperSources.Add` |
| [Writing to targets](docs/targets.md) | A `Target<TWriter, TName>` of your own for JSON, CSV lines, dictionaries or any writer: objects, rows, tables, readers, CSV files and your own sources written to it, flattening, what is left out |
| [How it is built](docs/internals.md) | One engine: a plan, sources, and back ends; running the tests |

## How fast

BenchmarkDotNet short runs on .NET 10, on one machine; time and memory per
call. Every benchmark first checks that each library returns the same result
as the hand-written code. [All tables, the versions measured and how to read
them](docs/measurements.md).

| Case | Hand-written | IsomerAce | Others, same run |
|---|---:|---:|---:|
| Map 1,000 rows from a reader | 15 µs, 133 KB | 17 µs, 133 KB | Dapper: 73 µs, 344 KB |
| Join of 1,000 rows into orders with 5 lines each (SQLite) | 0.95 ms, 141 KB | 1.18 ms, 146 KB | Dapper: 1.35 ms, 366 KB. EF Core: 3.03 ms, 661 KB |
| Map an object with 10 members | 8.2 ns | 9.4 ns | AutoMapper: 40 ns |
| Read a CSV file of 100,000 rows into objects | 51 ms, 96 MB | 17 ms, 12 MB | Sylvan: 16 ms. CsvHelper: 21 ms. Sep: 26 ms. All 12 MB |
| Write 10,000 objects to a SQL Server table | 17 ms, 7.6 MB | 11 ms, 1.4 MB | Dapper: 729 ms, 18 MB |
| Map a graph with cycles | 38 ns, 288 B | 165 ns, 288 B | AutoMapper: 660 ns, 960 B |

Against a database server the round trip is nearly all of the time, so
libraries differ there in memory, not speed.

## Not there yet

- **Native AOT.** The mappers are compiled at run time, so a JIT is needed.
- **Folding:** arrays are not collected. An unbuffered query folds only rows
  that come together, one parent after another.
  [More limits](docs/folding.md) apply to objects and dictionaries.
- **Against Dapper:** literal replacement in SQL text (`{=name}`), queries by
  a `Type` object instead of a type parameter, and returning the open reader.
- **Against AutoMapper:** conditions on a member, hooks before and after a
  map, a substitute value for null, profiles, open generic pairs, and derived
  types inside a query projection.
- **Providers:** tested on SQLite, SQL Server, PostgreSQL and `DataTable`.
  MySQL is untried, and a bulk insert there is one prepared insert per row.
- **CSV:** reading only; the library has no CSV writer of its own. A
  [target](docs/targets.md) of your own can write one.
- **JSON:** reading goes through `JsonDocument`, and there is no `JsonNode`, no
  polymorphism, no `JsonSerializerOptions` and only `[JsonPropertyName]` and
  `[JsonIgnore]` of System.Text.Json's attributes. [The list](docs/json.md#limits) is complete.
- **The .NET Standard build** (.NET Framework, Mono, Unity) gives the same
  results as the others, with a few limits: no `DateOnly` or `TimeOnly`, slower
  CSV reading, and savepoints in bulk insert only where the provider has them.
  [The list](docs/internals.md#the-builds) is complete.

## Origin

Grew out of DBReflector, a hand-written IL mapper for `DataRow` and
`SqlDataReader` from the early 2000s: one compiled method per result shape,
members bound to columns by name or by attribute. That idea is still the core.

## License

MIT. See [LICENSE](LICENSE).
