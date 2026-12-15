# IsomerAce

Maps data from one shape to another, close to the speed of hand-written
code: database rows to objects, objects to objects, dictionaries to objects.

- **One library** where you would otherwise take a micro-ORM and an object mapper.
- **Close to code written by hand**, in speed and in memory: each mapping is
  compiled on first use for the exact shapes involved. The
  [measurements](docs/measurements.md) say how close, case by case.
- **A join comes back as parents holding their children**, with no mapping code.
- **No dependencies.**

## Install

Needs .NET 10. Not on NuGet yet. Until it is, clone the repository and
reference the project:

```
git clone https://github.com/customation/isomerace
dotnet add reference isomerace/Customation.IsomerAce/Customation.IsomerAce.csproj
```

Once it is published:

```
dotnet add package Customation.IsomerAce
```

## A first look

```csharp
using Customation.IsomerAce;
using Customation.IsomerAce.Data;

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

// Anything you already hold: a dictionary, a DataRow, a DataTable, a reader.
Person person = Mapper<Person>.Map(values);
List<Customer> customers = Mapper<Customer>.MapAll(reader);
```

No configuration is needed for any of this. Names match by member name,
ignoring case and underscores, and values are converted where types differ.
The database layer is in the namespace `Customation.IsomerAce.Data`;
everything else is in `Customation.IsomerAce`.

## What it does

| | |
|---|---|
| [Queries](docs/queries.md) | `Query`, `QueryFirst`, `QuerySingle`, `Execute`, `ExecuteScalar`, `QueryMultiple`, unbuffered and async forms, parameters, stored procedures, table-valued parameters |
| [What a row can become](docs/rows.md) | Classes, records, structs, tuples, single values, dictionaries, `dynamic`; nested objects from prefixed columns; conversions |
| [Folding](docs/folding.md) | A join into parents with their children, from rows, flat objects or dictionaries: keys, collections inside and beside each other, any order |
| [`Mapper<T>`](docs/mapper.md) | One front for objects, dictionaries, rows, tables and readers; filling an existing object; copying |
| [Objects to objects](docs/objects.md) | Flattening and its reverse, collections, derived classes, graphs with cycles, checks for unmapped members, projections inside a LINQ query |
| [Measurements](docs/measurements.md) | Against hand-written code, Dapper, EF Core, linq2db, RepoDb, PetaPoco, AutoMapper, Mapster and Mapperly |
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
| Map a graph with cycles | 38 ns, 288 B | 165 ns, 288 B | AutoMapper: 660 ns, 960 B |

Against a database server the round trip is nearly all of the time, so
libraries differ there in memory, not speed.

## Not there yet

- **Native AOT.** The mappers are compiled at run time, so a JIT is needed.
- **Folding:** arrays are not collected, and an unbuffered query cannot fold.
  [More limits](docs/folding.md) apply to objects and dictionaries.
- **Against Dapper:** literal replacement in SQL text (`{=name}`), queries by
  a `Type` object instead of a type parameter, and returning the open reader.
- **Against AutoMapper:** conditions on a member, hooks before and after a
  map, a substitute value for null, profiles, open generic pairs, and derived
  types inside a query projection.
- **Providers:** tested on SQLite, SQL Server, PostgreSQL and `DataTable`.
  MySQL is untried.
- **Your own sources** cannot be registered yet; the source contract is internal.

## Origin

Grew out of DBReflector, a hand-written IL mapper for `DataRow` and
`SqlDataReader` from the early 2000s: one compiled method per result shape,
members bound to columns by name or by attribute. That idea is still the core.

## License

MIT. See [LICENSE](LICENSE).
