# Mapper: the front

`Mapper<T>` is the class you use to make a `T`. `Mapper` is the class you use to
write, and to register what holds for every mapping. The database is on the
connection.

- **Mapping is on `Mapper<T>`**: object to object, a dictionary, a row, a
  table, a reader, JSON, a CSV file, a source of your own, a deep copy.
- **Writing is on `Mapper`**: an object, a list or a reader to JSON text, a
  stream, a writer of yours.
- **The database is on the connection**: `Query`, `Execute`, `BulkInsert` and
  the rest of [queries](queries.md) and [CSV files and bulk insert](csv.md).
- **One way for each thing.** `Json`, `Csv` and a target's `To` do no mapping.
  They say where data comes from and where it goes, and you hand them to the
  mapper.

```csharp
using IsomerAce;
using IsomerAce.Data;
using IsomerAce.Json;

Order order = Mapper<Order>.Map(Json.From(text));                         // JSON text, bytes or a stream, to one object
List<Order> all = Mapper<Order>.MapAll(Json.From(utf8));                  // to a list
foreach (Order o in Mapper<Order>.Stream(Json.From(stream))) { }          // or one at a time
foreach (Order o in Mapper<Order>.Stream(Csv.File("orders.csv"))) { }     // a CSV file, one at a time, folded as it comes
await foreach (Order o in Mapper<Order>.StreamAsync(Csv.From(body), cancellationToken)) { }
OrderDto dto = Mapper<OrderDto>.Map(order);                               // object to object
Order copy = Mapper<Order>.DeepCopy(order);                               // a deep copy; Mapper.DeepCopy(order) is the same
string json = Mapper.Write(order, Json.ToText());                         // object to JSON text
Mapper.WriteAll(orders, Json.To(stream));                                 // a list, a reader or a sequence to a stream
await Mapper.WriteAllAsync(reader, Json.To(response.Body), cancellationToken);
Mapper.WriteAll(orders, Csv.ToFile("orders.csv"));                        // a CSV file: a header and a line for each
List<Order> rows = connection.Query<Order>(sql, new { id });              // the database
connection.BulkInsert("Product", Csv.File("products.csv"));               // a file into a table
```

## What `Mapper<T>` makes a `T` from

| You hand it | `Map` | `MapAll`, `Stream` |
|---|---|---|
| An object, a record, a struct | `Mapper<OrderDto>.Map(order)` | a list or sequence of them |
| A dictionary with string keys | `Mapper<Person>.Map(values)` | a list of them, folded |
| A `DataRow`, a `DataRowView`, the row a reader is on | `Mapper<Customer>.Map(dataRow)` | a `DataTable`, its `Rows`, a `DataView`, the remaining rows of a reader |
| A source of your own | `Mapper<Summary>.Map(ticket)` once registered, or `Mapper<Summary>.Map(source.Item(line))` | `Mapper<Summary>.MapAll(source.Items(lines))` |
| JSON: `Json.From(text)`, `Json.From(utf8)`, `Json.From(stream)`, `Json.File(path)` | the one document | the elements of an array |
| A CSV file: `Csv.File(path)`, `Csv.From(stream)` | the first row | one object per row, or per key where rows are folded |
| An input of your own | what its `Map` gives | what its `MapAll` and `Stream` give |

```csharp
OrderDto dto = Mapper<OrderDto>.Map(order);
Person person = Mapper<Person>.Map(values);                       // a Dictionary<string, object?>
Customer customer = Mapper<Customer>.Map(dataRow);
Mapper<Customer>.Map(dataRow, existing);                          // onto an existing object
List<Customer> fromTable = Mapper<Customer>.MapAll(table);
List<Customer> customers = Mapper<Customer>.MapAll(reader);       // the remaining rows
List<Customer> awaited = await Mapper<Customer>.MapAllAsync(reader);
foreach (Customer next in Mapper<Customer>.Stream(reader)) { }    // one at a time; the reader stays yours
Func<DbDataReader, Customer> read = Mapper<Customer>.For(reader); // looked up once, for a loop
```

The source type is taken from the argument as declared, so
`Mapper<OrderDto>.Map(order)` is the mapping of the pair `Order` to `OrderDto`.
A source declared as `object` is mapped as the type it has at run time, and
null gives the target's default. `Mapper<TSource, TTarget>` is the form that
names both types, to configure and check a pair: it holds `Configure`,
`Projection`, `UnmappedMembers` and `AssertMapped`
([objects](objects.md)). A pair's configuration holds for `Mapper<TTarget>`
when the source is declared as that pair's source type. Rows, tables and
readers have nothing to configure: their columns decide.

`Map` takes one item and `MapAll` many: a `DataTable`, its `Rows`, a list, any
sequence, a reader, or an input. A reader or `IDataRecord` is mapped from the
row it is on, with its columns checked on each call. `Map` of a table or a list,
or `MapAll` of a single object, throws `InvalidOperationException`. A
`DataRow` is mapped by the columns of its table.

Any value is a source to the compiler, so what is wrong is found when the call
runs. JSON text, bytes or a stream are data only once they are an input:
`Mapper<Order>.Map(stream)` maps the members of the `Stream` object, which an
`Order` has none of, and `Mapper<Order>.Map(Json.From(stream))` reads the
JSON. An input makes new objects: `Map(input, existing)` throws
`InvalidOperationException`.

Given an existing object as a second argument, `Map` sets its members and
returns it. From a row or a reader, a member whose column is null or absent
keeps its value, and a nested object the target already holds is filled in
place. A class mapped to itself gives a copy one level deep, through `Map`
and per element through `MapAll`: its lists are shared with the original,
unless the pair says `CopyCollections()` (new collections with the same
elements) or `EmptyCollectionsForNull()` (an empty one for a null)
([objects](objects.md#a-copy-with-collections-of-its-own)). A copy of
everything that can be reached is `Mapper<T>.DeepCopy(value)`, or
`Mapper.DeepCopy(value)` with the type taken from the argument
([deep copies](copying.md)).

A source declared as an interface has the members of the interfaces it
inherits too: `Mapper<BlueprintModel>.Map<IBlueprint>(blueprint)` maps `Id` and
`Name` of `IEntity` and `INamed`, as well as what `IBlueprint` declares itself
([objects](objects.md#from-an-interface)).

## One at a time

`Stream` hands the objects out one at a time, from a reader, a sequence or an
input, and `StreamAsync` does the same without blocking, also from an
`IAsyncEnumerable<T>`. Where the target holds a collection of objects (an order
with its lines), the rows that come together are folded into one object, and it
is handed out when the rows of the next one begin; see [folding as the rows
come](folding.md#folding-as-the-rows-come). One key is kept for each object
handed out, so that one whose rows come apart is found: memory grows with the
number of objects, by a key each, and not by the objects. A list of `DataRow`s
is folded as the rows of its table are.

```csharp
foreach (Order next in Mapper<Order>.Stream(flatLines)) { }      // flat objects with OrderId, Lines... folded as they come
```

`MapAllAsync` takes a reader or an input. The items of an `IAsyncEnumerable<T>`
are mapped as they arrive, by `StreamAsync`; `MapAll` and `MapAllAsync` of one
say so.

A reader or sequence that is handed in stays the caller's: it is read, not
closed. An input is opened when the first object is asked for and closed when
the enumeration ends or is left, so `foreach (Order o in
Mapper<Order>.Stream(Csv.File(path)))` closes the file, also after a `break`.
`MapAll` and `Map` of an input close what they opened too, also when mapping
throws. `Json.File(path)` is opened and closed the same way. A stream handed to `Csv.From(stream, leaveOpen: true)` is left open.

## Looking a method up once

`Mapper<TTarget>.For<TSource>()` is the compiled method of the pair, to look up
once before a loop; it maps as `Map` does. With a sample, `For(sample)` gives the
method for sources of the same shape: for a reader the result it is on, for a row
the rows of its table, and for an object declared as `object`, objects of the
class the sample has. An object declared as its class or a base class has the
method of the pair, as `Map` maps it; cast the sample to `object` for the method
of its own class.

```csharp
Func<OrderDto, Order> toOrder = Mapper<Order>.For<OrderDto>();
Func<object, OrderDto> byClass = Mapper<OrderDto>.For<object>(sample);   // the class the sample has
```

## A value for the call

`Mapper<TTarget>.With(value)` makes the calls that follow with a value for the
functions that need one besides the source (`Set` and `Mapper.AddConversion`
with a second parameter), for `Map` and `MapAll`, onto a new object or an
existing one ([objects](objects.md#a-value-for-the-call)). `For`, `Stream` and
`MapAllAsync` give a method, a sequence or a task that runs later, and take no
value.

## Inside a query

`Mapper<OrderDto>.Project(query)` maps the elements of an `IQueryable<Order>`:
a provider that translates queries gets the projection as an expression and
fetches only the columns the target needs ([objects](objects.md#inside-a-query)).

## What is on `Mapper`

The members that have no `T`:

| Member | What it does |
|---|---|
| `Write(item, output)` | writes one item to an output: `Json.ToText()`, `Json.ToUtf8()`, `Json.To(stream)`, `Csv.ToText()`, `Csv.ToUtf8()`, `Csv.To(stream)`, `Csv.ToFile(path)`, `target.To(writer)`, or an output of your own |
| `WriteAll(items, output)` | writes a list, a table, a reader or a sequence as a collection |
| `WriteAllAsync(items, output, cancellationToken)` | the same without blocking, for a reader, a sequence of either kind, a table or its rows |
| `DeepCopy(value)` | a [deep copy](copying.md): `Mapper<T>.DeepCopy(value)` with the type taken from the argument |
| `AddSource(source)` | registers a [source](sources.md#registration) of your own for an item type |
| `AddConversion(convert)` | registers a [conversion](rows.md) from one type to another, with or without a value for the call |
| `ShareOnCopy<T>()`, `CopyWith<T>(copy)` | rules for [deep copies](copying.md#registering-how-a-class-is-copied) |

Registrations are for the process, and are made at start-up, before anything is
mapped: a method compiled before keeps what it was compiled with.

## Inputs and outputs

`Json.From` and `Json.File`, `Csv.File` and `Csv.From`, and a source's `Item` and `Items`, give
an **input**: data, with what reads it. `Json.ToText`, `Json.ToUtf8`, `Json.To`, `Csv.ToText`, `Csv.ToUtf8`, `Csv.To`, `Csv.ToFile`
and a target's `To` give an **output**: a place, with what writes to it. Both are
small values that do nothing until they are handed to `Mapper<T>` or `Mapper`.
You can make one of your own for a format of your own, written on the same
public contract as the JSON one: [an input of your own](sources.md#an-input-of-your-own) and
[an output of your own](targets.md#an-output-of-your-own).

Any `IDataReader` works. A `DbDataReader` gets a mapper tuned to its class;
a reader that is not one (some legacy readers) is read through the interface,
with the same results.

[Back to the README](../README.md)
