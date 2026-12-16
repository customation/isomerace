# CSV files and bulk insert

```csharp
using Customation.IsomerAce.Data;

// A file straight into a table. Nothing is held in memory.
long rows = connection.BulkInsert("Orders", Csv.Read("orders.csv"));

// The two halves on their own.
foreach (Order order in Csv.Read<Order>("orders.csv")) { ... }        // a file as objects, one at a time
long written = connection.BulkInsert("Orders", orders);               // objects into a table
long copied = target.BulkInsert("Orders", source.ExecuteReader(sql)); // one database into another
```

Each has an `Async` form: `Csv.ReadAsync<T>` gives an `IAsyncEnumerable<T>`,
and `BulkInsertAsync` takes a cancellation token.

## Reading a CSV file

`Csv.Read(path)` or `Csv.Read(stream)` gives a `CsvReader`, which is a
`DbDataReader`: forward only, one row at a time, with the column names from
the header. Anything that takes a reader takes it: `BulkInsert`,
`Mapper<T>.MapAll`, your own loop.

`Csv.Read<T>(path)` gives one `T` per row, through the same compiled mappers
as a query: classes, records, structs, nullable and enum members, columns
matched to members by name. The file is opened when the loop starts and
closed when it ends or is left. `Csv.ReadAsync<T>` never reads the stream
synchronously, header included, so it can read a request body.

A file that is a join (an order on each of its lines) is folded as it is read
when `T` has a collection member: each order is handed out when the rows of
the next one begin. The rows of one order must come together; see
[Folding as the rows come](folding.md#folding-as-the-rows-come).
`Mapper<Order>.MapAll(Csv.Read(path))` reads the whole file first and takes
the rows in any order.

The file is read as bytes into one buffer and split where it lies. A field
becomes a string only when a string is asked for: an `int` member or an
integer column is read from the bytes of the field.

### The format

- Fields are separated by a comma, or by `CsvOptions.Delimiter`.
- Rows end with LF, CRLF or a lone CR. The last row needs no line end. An
  empty line is skipped.
- A field that starts with a double quote runs to the closing quote. It may
  hold delimiters and line ends, and `""` inside it is one quote. A quote
  inside an unquoted field is an ordinary character.
- **An empty field is null; `""` is the empty string.** This is the rule of
  PostgreSQL's `COPY`, and it is what lets a file say which of the two it
  means.
- Every row must have as many fields as the header. A row that does not is an
  error that names the line: a file that loads a database is not guessed at.
- The first row holds the column names, taken as written. For a file without
  one, set `HasHeader = false` and give `Columns`, or take `Column1`,
  `Column2` and so on.
- UTF-8, with or without a byte order mark. UTF-16 with a mark is recognised;
  any other encoding is named in `CsvOptions.Encoding`. Bytes that are not
  valid UTF-8 are an error, not replacement characters.

```csharp
CsvOptions options = new() { Delimiter = ';', HasHeader = false, Columns = ["Id", "Name", "Price"] };
```

### Values

Numbers, dates and times are read with the invariant culture: a point for
decimals, ISO 8601 for dates (`2026-03-01`, `2026-03-01T14:30:00`,
`2026-03-01 14:30:00.123Z`). A date that ends in `Z` is UTC; one with no zone
has none; a `DateTimeOffset` with no offset is taken as UTC, so a file means
the same on every machine. `bool` takes `true` and `false` in any case, and
`1` and `0`. Spaces around a number or a date are passed over; a string keeps
them.

A value that cannot be read is an error that names the line, the column and
the text. A conversion of your own from `string`, registered with
`MapperConversions.Add`, is used in place of the built-in reading for that
type.

## Bulk insert

`BulkInsert(table, rows)` writes every row and returns how many. The rows are
a reader (a CSV file, another query) or any sequence of objects.

- **Columns go by name**, as members do: ignoring case, and failing that
  ignoring underscores, so `order_id` goes to `OrderId`. The order of the
  columns does not matter.
- **A column the table does not have is an error**, naming it. Data is not
  dropped silently. A table column the rows do not have is left out of the
  insert, so its default applies.
- **Identity columns are left to the database** unless `keepIdentity: true`.
  Computed and row version columns are always left out.
- **Each value is converted to its column's type**: text from a file into
  numbers and dates, an enum into its number or its name, an `int` into a
  `bigint`.
- **All rows or none.** Without a transaction of yours the insert runs in its
  own. Inside yours it runs in a savepoint, so a failed or cancelled insert
  leaves your transaction as it was and usable: checked on SQL Server,
  PostgreSQL and SQLite. On .NET Framework a provider has savepoints when its
  transaction has public `Save` and `Rollback` methods that take a name, as
  those three have. A provider without savepoints leaves the rows written
  before the failure in your transaction: roll it back.
- **A column that can never be converted is refused before anything is
  written**, naming both columns and both types. One value that fails (text
  that is not a number) is an error naming both columns and, for a file, the
  line.
- **The column names of the rows choose the columns that are written.** A
  file from someone you do not trust must not go into a table that has
  columns it must not set.
- **The table name is SQL, not data.** It goes into the statement as written,
  schema and quoting included (`dbo.Orders`, `"Order Lines"`), so it must
  never come from a user's input. Column names are quoted.

How the rows are written depends on the connection:

| Connection | Written with |
|---|---|
| SQL Server (`Microsoft.Data.SqlClient`, `System.Data.SqlClient`) | `SqlBulkCopy`, streaming, constraints checked and triggers fired as for an insert |
| PostgreSQL (`Npgsql`) | Binary `COPY` |
| Any other (SQLite, MySQL, ...) | One prepared insert, run once per row in one transaction |

The library has no dependency on a provider: the provider's bulk interface
is found on the connection it is given. A class that wraps a connection (a
profiler's) is written with the prepared insert; behind such a wrapper
PostgreSQL does not say which columns are serial, so an id column in the rows
is written as given.

A reader that feeds a bulk insert must come from another connection than the
one written to; a connection cannot read and write at once.

### Provider notes

- **`commandTimeout`** is the seconds each command may run. SQL Server's bulk
  copy takes it for the whole copy, and has no limit when it is not given
  (its own default of 30 seconds would end a large load). Zero is no limit.
- **PostgreSQL** 12 or later. Into `timestamp` a `DateTime` is written as the
  clock time it holds. Into `timestamptz` a UTC value goes as it is, a local
  one is converted, and one of no kind is taken as UTC; a `DateTimeOffset`
  goes in as the same moment. These rules are for single values, not for the
  elements of an array column.
- **SQLite** reports only `integer`, `real`, `text` and `blob` columns with a
  type. A column declared with another standard name (`boolean`, `numeric`,
  `datetime`, `date`, `uuid`) is written as that type, as an insert with a
  parameter of that type would: a `bool` as 1 or 0, a `datetime` as
  `2026-03-01 14:30:00`, a `date` as `2026-03-01`.
