![IsomerAce: five atoms in a chain, and the same five arranged as a star](docs/images/logo.svg)

# IsomerAce

Maps data from one shape to another, close to the speed of hand-written
code: database rows to objects, objects to objects, dictionaries to objects.

- **One front.** `Mapper<T>` makes a `T` from what you hand it: an object, a
  dictionary, a row, a reader, JSON, a CSV file. `Mapper` writes. The database
  stays on the connection.
- **One library** where you would otherwise take a micro-ORM and an object mapper.
- **Close to code written by hand**, in speed and in memory: each mapping is
  compiled on first use for the exact shapes involved. The
  [measurements](docs/measurements.md) say how close, case by case.
- **A join comes back as parents holding their children**, with no mapping
  code, also from a streamed query: each parent is handed out when its rows end.
- **A CSV file streams into a table**, or into objects, through the same
  compiled mappers, and a query, a list or a table streams out to one.
- **Deep copies** of any object graph, with its sharing and cycles, and no
  constructor or setter needed: `Mapper<Order>.DeepCopy(order)`, or
  `Mapper.DeepCopy(order)`.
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

The package is [IsomerAce on nuget.org](https://www.nuget.org/packages/IsomerAce):

```
dotnet add package IsomerAce
```

The same signed package is on the
[releases page](https://github.com/customation/isomerace/releases/latest) for
each version.

## A first look

```csharp
using IsomerAce;
using IsomerAce.Data;
using IsomerAce.Json;

// Mapping is on Mapper<T>: hand it what you have, and a T comes out.
Order order = Mapper<Order>.Map(Json.From(text));                        // JSON text, bytes or a stream, to one object
List<Order> all = Mapper<Order>.MapAll(Json.From(utf8));                 // or to a list
foreach (Order o in Mapper<Order>.Stream(Json.From(stream))) { }         // or one at a time
foreach (Order o in Mapper<Order>.Stream(Csv.File("orders.csv"))) { }    // a CSV file, one at a time; closed at the end
await foreach (Order o in Mapper<Order>.StreamAsync(Csv.From(body), cancellationToken)) { }
OrderDto dto = Mapper<OrderDto>.Map(order);                              // object to object, by member name
Order copy = Mapper<Order>.DeepCopy(order);                              // a deep copy; Mapper.DeepCopy(order) is the same

// Writing is on Mapper: an object, and where it goes.
string json = Mapper.Write(order, Json.ToText());
Mapper.WriteAll(orders, Json.To(stream));                                // a list, a reader or a sequence
await Mapper.WriteAllAsync(reader, Json.To(response.Body), cancellationToken);
Mapper.WriteAll(orders, Csv.ToFile("orders.csv"));                       // a CSV file; also Csv.ToText(), ToUtf8() and To(stream)

// The database is on the connection.
List<Order> rows = connection.Query<Order>("select * from Orders where Id = @id", new { id });
connection.BulkInsert("Product", Csv.File("products.csv"));              // a file into a table
```

`Json.From`, `Json.File` and `Csv.File` say where data comes from, and `Json.ToText`,
`Json.To` and `Csv.ToFile` where it goes. They do no mapping: that is done by `Mapper<T>` and
`Mapper`, the same way for every kind of data. [`Mapper<T>`](docs/mapper.md)
has the rule in full.

A join comes back as parents holding their children, and parameters come from
an object:

```csharp
// One Order per order, each holding its lines.
List<Order> orders = connection.Query<Order>("""
    select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct, l.Quantity as LinesQuantity
    from Orders o left join Lines l on l.OrderId = o.Id
    """);

// Parameters come from an object; a collection is expanded for "in".
List<Product> tools = connection.Query<Product>(
    "select * from Product where Kind = @kind and Id in @ids",
    new { kind = Kind.Tool, ids = new[] { 1, 2, 3 } });

// Anything you already hold: a dictionary, a DataRow, a DataTable, a reader.
Person person = Mapper<Person>.Map(values);
List<Customer> customers = Mapper<Customer>.MapAll(reader);
```

Where the data is not rows, objects or dictionaries, write a source for it: a
class that says which values an item has and how each is read. The engine does
the conversions, nested objects, collections and folding, and compiles the
method. [Your own sources](docs/sources.md) has a fixed-width line and a JSON
element as examples, and how to make an input of your own for `Mapper<T>`.

The other way round, a target says how values are written to a writer of
yours: a `Utf8JsonWriter`, a line of a CSV file, a dictionary being built. The
engine reads the values from an object, a dictionary, a row, a table, a reader,
a CSV file or a source of your own, and compiles the method that makes the
calls. [Writing to targets](docs/targets.md) has a JSON, a CSV and a dictionary
target as examples, and how to make an output of your own for `Mapper`.

JSON is both: a source and a target of the library's own, written on the same
public API. [JSON](docs/json.md) has the rules, and where the text differs from
`JsonSerializer`'s.

No configuration is needed for any of this. Names match by member name,
ignoring case and underscores, and values are converted where types differ.
The database layer is in the namespace `IsomerAce.Data`, JSON in
`IsomerAce.Json`; everything else is in `IsomerAce`.

## What it does

| | |
|---|---|
| [Queries](docs/queries.md) | `Query`, `QueryFirst`, `QuerySingle`, `Execute`, `ExecuteScalar`, `QueryMultiple`, unbuffered and async forms, parameters, stored procedures, table-valued parameters |
| [What a row can become](docs/rows.md) | Classes, records, structs, tuples, single values, dictionaries, `dynamic`; nested objects from prefixed columns; conversions |
| [CSV files and bulk insert](docs/csv.md) | A CSV file as objects through `Mapper<T>`, or as a reader; objects, rows and readers written as CSV; rows, objects or a file written to a table with `SqlBulkCopy`, PostgreSQL `COPY`, inserts of many rows on MySQL or a prepared insert |
| [Folding](docs/folding.md) | A join into parents with their children, from rows, flat objects or dictionaries: keys, collections inside and beside each other, any order; folding a streamed query or file as it comes |
| [`Mapper<T>`](docs/mapper.md) | The front: objects, dictionaries, rows, tables, readers, JSON and CSV in, objects out; filling an existing object; one at a time; writing with `Mapper`; the rule |
| [Objects to objects](docs/objects.md) | Flattening and its reverse, collections, derived classes, graphs with cycles, checks for unmapped members, projections inside a LINQ query |
| [Deep copies](docs/copying.md) | `Mapper<T>.DeepCopy` of any object graph, field by field, with its sharing and cycles; what is copied and what is passed on, collections, `ShareOnCopy` and `CopyWith`, limits |
| [Measurements](docs/measurements.md) | Against hand-written code and the libraries that do the same jobs, case by case |
| [JSON](docs/json.md) | `Json.From` and `Json.File` into `Mapper<T>`, a large array streamed one element at a time; `Json.ToText`, `ToUtf8` and `To` out of `Mapper.Write`, `WriteAll` and `WriteAllAsync` for a reader, a sequence or a table; names, enums, dictionaries, `JsonElement` members, options, and what differs from `JsonSerializer` |
| [Your own sources](docs/sources.md) | A `Source<TItem>` of your own for lines of text, JSON or any other item: values by name or probed per item, conversions, failures, folding and streaming, registration with `Mapper.AddSource`; an input of your own |
| [Writing to targets](docs/targets.md) | A `Target<TWriter, TName>` of your own for JSON, CSV lines, dictionaries or any writer: objects, rows, tables, readers, CSV files and your own sources written to it, flattening, what is left out; an output of your own |
| [How it is built](docs/internals.md) | One engine: a plan, sources, and back ends; running the tests |

## How fast

BenchmarkDotNet short runs on .NET 10, on one machine; time and memory per
call. Every benchmark first checks that each library returns the same result
as the hand-written code. [All tables, the versions measured and how to read
them](docs/measurements.md).

| Case | Hand-written | IsomerAce | Others, same run |
|---|---:|---:|---:|
| Map 1,000 rows from a reader | 15 µs, 133 KB | 18 µs, 133 KB | Dapper: 74 µs, 344 KB |
| Join of 1,000 rows into orders with 5 lines each (SQLite) | 1.00 ms, 141 KB | 1.22 ms, 146 KB | Dapper: 1.43 ms, 366 KB. EF Core: 3.21 ms, 661 KB |
| Map an object with 10 members | 8.4 ns | 9.5 ns | AutoMapper: 43 ns |
| Read a CSV file of 100,000 rows into objects | 54 ms, 96 MB | 18 ms, 12 MB | Sylvan: 17 ms. CsvHelper: 22 ms. Sep: 28 ms. All 12 MB |
| Write 100,000 objects as CSV | 21 ms, 23 MB; with spans 18 ms, 0.8 MB | 12 ms, 0.2 KB | CsvHelper: 10 ms, 0.4 KB. Sep: 34 ms, 7 KB |
| Write 10,000 objects to a SQL Server table | 17 ms, 7.6 MB | 12 ms, 1.4 MB | Dapper: 798 ms, 18 MB |
| Map a graph with cycles | 40 ns, 288 B | 153 ns, 288 B | AutoMapper: 626 ns, 960 B |
| Deep copy of 1,000 orders with an address and 5 lines each | 72 µs, 453 KB | 216 µs, 422 KB | DeepCloner: 1.64 ms, 1,163 KB. Mapster: 84 µs, 453 KB |

In a query against a database server the round trip is nearly all of the time,
so libraries differ there in memory, not speed. A write of many rows differs in
both: one statement for each row is one round trip for each row.

## Not there yet

- **Native AOT.** The mappers are compiled at run time, so a JIT is needed.
- **Folding:** arrays are not collected. An unbuffered query folds only rows
  that come together, one parent after another.
  [More limits](docs/folding.md) apply to objects and dictionaries.
- **Queries:** literal replacement in SQL text (`{=name}`), queries by
  a `Type` object instead of a type parameter, and returning the open reader.
- **Object mapping:** conditions on a member, hooks before and after a
  map, a substitute value for null, profiles, open generic pairs, and derived
  types inside a query projection.
- **Providers:** tested on SQLite, SQL Server, PostgreSQL, MySQL (with
  MySqlConnector) and `DataTable`. Others are untried, and a bulk insert there
  is one prepared insert per row.
- **JSON:** there is no `JsonNode`, no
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
