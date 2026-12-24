# Queries

```csharp
using IsomerAce.Data;

List<Product> tools = connection.Query<Product>(
    "select * from Product where Kind = @kind and Id in @ids",
    new { kind = Kind.Tool, ids = new[] { 1, 2, 3 } });

Product? one = await connection.QueryFirstOrDefaultAsync<Product>("select * from Product where Id = @id", new { id });
int changed = connection.Execute("update Product set Price = @Price where Id = @Id", products);   // once per element
long count = connection.ExecuteScalar<long>("select count(*) from Product");

await foreach (Product product in connection.QueryUnbufferedAsync<Product>(sql)) { ... }   // streamed
await foreach (Order order in connection.QueryUnbufferedAsync<Order>(joinSql)) { ... }       // streamed, each order with its lines

var rows = connection.Query<Product, Maker, (Product, Maker?)>(joinSql, (product, maker) => (product, maker));

using MultipleResults results = connection.QueryMultiple("select ...; select ...");
List<Country> countries = results.Read<Country>();
```

Methods on `DbConnection`: `Query`, `QueryFirst`, `QueryFirstOrDefault`,
`QuerySingle`, `QuerySingleOrDefault`, `QueryUnbuffered`, `Execute`,
`ExecuteScalar`, `QueryMultiple`, and `Query` over two to seven joined objects,
each with an `Async` form. A closed connection is opened for the call.

## Parameters

Parameters come from an object's public properties and fields, or from a
dictionary. Enums go in as numbers. A collection is expanded for `in`
(PostgreSQL gets it as one array parameter).

`QueryParameters` is for what an object's members cannot say: a database type,
a size, an output direction.

```csharp
QueryParameters parameters = new QueryParameters(new { customerId })
    .Add("total", dbType: DbType.Decimal, direction: ParameterDirection.Output, precision: 18, scale: 2)
    .Add("result", dbType: DbType.Int32, direction: ParameterDirection.ReturnValue);

connection.Execute("dbo.CustomerTotal", parameters, commandType: CommandType.StoredProcedure);
decimal total = parameters.Get<decimal>("total");
```

`parameters.Names` lists the names it holds, in the order a command gets them
(the members of the objects first, then what was added one by one), for code
that writes the command text from them:
`$"select * from totals({string.Join(", ", parameters.Names.Select(name => "@" + name))})"`.

A table goes in as one parameter (SQL Server):
`new { ids = table.AsTableValuedParameter("dbo.IdList") }`.

Two settings, made once at start-up:

```csharp
ParameterConversions.Add<Money, decimal>(money => money.Amount);   // how a type of yours is passed
ParameterConversions.UseType<DateTime>(DbType.DateTime2);          // SQL Server datetime2 columns
```

With more than one kind of database in a program, name the provider's parameter
class so the setting applies there only: `UseType<SqlParameter, DateTime>(DbType.DateTime2)`.

Without the second, SQL Server takes a `DateTime` parameter as `datetime` and
rounds it to about 3 ms. That is the provider's default, left alone because
`datetime` columns compare correctly only with `datetime` parameters.

## Provider notes

- PostgreSQL arrays are single values: `int[]` and `string[]` members and
  parameters work as they are. Use `= any(@ids)`; `in @ids` is not expanded there.
- PostgreSQL stores a `DateTime` in `timestamptz` only when its kind is UTC,
  and reads it back as UTC. That is the provider's rule.
- MySQL has no array columns or parameters: `in @ids` is expanded. It has no
  type for a moment with an offset either: a `DateTimeOffset` parameter is
  written as its time in UTC, and a `datetime` or `timestamp` column, scalar or
  output parameter read into a `DateTimeOffset` is taken as UTC, so it is the
  moment that was written. That holds for the queries here, also through a
  connection class that wraps the provider's (a profiler's). A reader of such a
  class that you hand to `Mapper<T>` yourself, and a `DataTable`, do not say that
  they are MySQL's: there the time is taken to be in the machine's zone.
- MySQL's `tinyint(1)` is a `bool` and `char(36)` a `Guid`, with MySqlConnector's
  default settings: a 5 in a `tinyint(1)` is read into an `int` as 1. An enum
  parameter is a number here too, and MySQL counts the names of an `enum` column
  from 1: pass the name, as text, for one of those.
- A null `TimeSpan` parameter is sent without a type, because it is a time of
  day to SQL Server and an interval to PostgreSQL.

[Back to the README](../README.md)
