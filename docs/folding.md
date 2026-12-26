# Folding: a join into parents with their children

A member that is a collection of objects is collected from the rows: each row
gives one element, built from the columns named with the member's name in
front, and rows with the same key become one object.

```csharp
class Order { public int Id; public string Customer; public List<Line> Lines; }
class Line  { public int Id; public string Product; public int Quantity; }

List<Order> orders = connection.Query<Order>("""
    select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct, l.Quantity as LinesQuantity
    from Orders o left join Lines l on l.OrderId = o.Id
    """);
```

One `Order` per order comes back, each holding its lines. An order without
lines (the left join found none) has an empty list.

- **The key** says which rows are the same object: the members marked `[Key]`
  (several make a composite key; on a positional record write
  `[property: Key]`), else the member named `Id`, else the class name followed
  by `Id` (`OrderId`). A class that collects must have one and the query must
  select it. The key may be a number, text, a date, a `Guid` or another value
  type, nullable or not. A row whose key is null holds no object.
- **The element's key makes the collection.** `Lines` is collected because the
  query selects `LinesId`. A column that merely starts with the member's name
  (`LinesTotal`) starts nothing, and a class without a key is not collected.
  A row where `LinesId` is null has no line. Beside a collection that is
  collected, values for one that cannot be (`MemosText`, where a memo has no
  key) are an error: joined in, they would repeat every line.
- **Row order does not matter.** The rows of an order need not come together,
  so no `order by` is needed. Orders come back in the order they first appear.
- **Collections inside collections** work the same way, with the names put
  together: `Customer.Orders[].Lines[]` from `OrdersId`, `OrdersLinesId`.
- **Collections beside each other** (`Lines` and `Payments` on one order, from
  one query) multiply the rows, so each line comes once per payment. The
  elements are then recognised by their own key and kept once.
- **The collection** may be a `List<T>`, an interface a list satisfies
  (`IList<T>`, `ICollection<T>`, `IEnumerable<T>`, `IReadOnlyList<T>`), or a
  class of your own with a parameterless constructor and `ICollection<T>`,
  such as `HashSet<T>`. One that the constructor made is used as it is. Arrays
  are not collected.
- **Records** work as elements and as parents, also when the constructor
  takes the collection: it is passed empty and filled afterwards. **Structs** work
  as elements.
- Collections are read up to three deep. Deeper ones are refused, not left empty.
- From the second row of an order on, only the order's key is read.

This holds for `Query`, `QueryFirst` and `QuerySingle` (the first order with
all its lines), `QueryMultiple`, and `Mapper<T>.MapAll` and `MapAllAsync` over
a reader, a `DataTable` or rows. Elsewhere a row is taken on its own and gives
the order with the one line that row holds: `Mapper<T>.Map(row)`, the method
from `Mapper<T>.For(reader)`, and the objects of a `Query<T1, T2, TResult>`
with `splitOn`. `Mapper<T>.Map(row, existing)` leaves collections alone.

## Folding as the rows come

`QueryUnbuffered`, `QueryUnbufferedAsync`, and `Mapper<T>.Stream` and
`StreamAsync` over a reader, a sequence, a CSV file or any other input fold too,
and hand each order out as soon as it is whole: when the first row of
the next order has been read, and the last one when the rows end. A result of
any size is folded without holding it.

```csharp
await foreach (Order order in connection.QueryUnbufferedAsync<Order>(
    "select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct " +
    "from Orders o left join Lines l on l.OrderId = o.Id order by o.Date, o.Id"))
{
    // order.Lines is complete here
}
```

An `IAsyncEnumerable<Order>` is what a SignalR hub method or a minimal API
endpoint streams, so a client gets whole orders while the database is still
sending rows.

- **The rows of one order must come together.** Among themselves they come in
  any order, and the orders need not be in order of their keys: `order by
  o.Date, o.Id` is fine.
- **An order whose rows come apart is an error.** When a key comes again after
  its order was handed out, the enumeration throws an
  `InvalidOperationException` that names the class and the key, after the
  orders before it. An order is never handed out twice. `Query` takes rows in
  any order.
- **Memory:** the order being made and the one last handed out, and one key
  per order handed out, which is how a key that comes again is known.
- **A row that cannot be read** fails as it does in `Query`. The orders that
  were whole before it are handed out first.

`QueryFirst` for a class with a collection member does not ask the provider
for a single row, because the first object may span several: write a `where`
that selects the one order when the table is large.

## Flat objects and dictionaries

The same holds for a list of flat objects, and for a list of dictionaries.

```csharp
record OrderRow(int Id, string Customer, int? LinesId, string? LinesProduct, int? LinesQuantity);

List<Order> orders = Mapper<Order>.MapAll(orderRows);          // a List<OrderRow>

List<Dictionary<string, object?>> dictionaries =
[
    new() { ["Id"] = 1, ["Customer"] = "Ada", ["LinesId"] = 10, ["LinesProduct"] = "Bolt", ["LinesQuantity"] = 2 },
    new() { ["Id"] = 1, ["Customer"] = "Ada", ["LinesId"] = 11, ["LinesProduct"] = "Nut", ["LinesQuantity"] = 5 },
];
List<Order> same = Mapper<Order>.MapAll(dictionaries);         // one order with two lines
```

- **Objects:** the element's members carry the collection's name in front
  (`LinesId`), as columns do. A member that is null counts as not there, so a
  nullable `LinesId` that is null means the row has no line.
- **Dictionaries:** many dictionaries mapped together are taken to be alike,
  as the rows of a table are. The keys of the first one say which members and
  collections there are; a key that only later ones have is not read. When the
  first has no element key (`LinesId`), each dictionary is mapped on its own
  as before. Names match ignoring case, then ignoring underscores. A value may
  be of any type and is compared as what it is: the number 1 and the text "1"
  are different keys.
- **One dictionary on its own** (`Mapper<Order>.Map(dictionary)`) is mapped
  by its own keys, [objects inside it](objects.md#from-a-dictionary) included, and
  collects nothing: only a list says that the dictionaries are alike.
- **The list must say what it holds:** a `List<OrderRow>`, an array, any
  `IEnumerable<OrderRow>`. A sequence of `object`, or one without an element
  type, has each item mapped on its own.
- A null item is passed over when the list folds.
- One object on its own (`Mapper<Order>.Map(orderRow)`) gives the order with
  the one line it holds.
- A source that has the element's key by coincidence (a `MembersId` that is no
  member's id) is taken for a join all the same. `Ignore` the collection in the
  pair's configuration where none is meant.
- A pair configured with `Derived` or `PreserveReferences` is not folded:
  each source is mapped on its own, as that pair was asked to.
- `Projection` for a pair that folds is refused: a query cannot collect across
  its rows. Map the query's results with `MapAll`.
- Mapping an object that already holds its lines (`Order` to `OrderDto`) is
  not a fold: each line is mapped where it is.

[Back to the README](../README.md)
