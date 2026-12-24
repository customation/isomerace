# CSV files and bulk insert

```csharp
using IsomerAce.Data;

// A file straight into a table. Nothing is held in memory.
long rows = connection.BulkInsert("Orders", Csv.File("orders.csv"));

// The two halves on their own.
foreach (Order order in Mapper<Order>.Stream(Csv.File("orders.csv"))) { ... }   // a file as objects, one at a time
long written = connection.BulkInsert("Orders", orders);                         // objects into a table
long copied = target.BulkInsert("Orders", source.ExecuteReader(sql));           // one database into another
```

Each has an `Async` form: `Mapper<T>.StreamAsync(Csv.File(path))` gives an
`IAsyncEnumerable<T>`, and `BulkInsertAsync` takes a cancellation token.

## Reading a CSV file

A CSV file is data that you hand to `Mapper<T>`: `Csv.File(path)` is the
file, and `Csv.From(stream)` a stream of CSV, such as a request body. Neither
reads anything until the mapper does.

| | |
|---|---|
| `Mapper<T>.Stream(Csv.File(path))` | One `T` per row, handed out as the file is read. |
| `Mapper<T>.MapAll(Csv.File(path))` | A `List<T>` of the whole file. |
| `Mapper<T>.StreamAsync(Csv.From(stream), ct)` | The same without blocking. |
| `Mapper<T>.Map(Csv.File(path))` | The first row, or the default of `T` for a file without rows. |
| `Csv.File(path).Open()` | A `CsvReader`, for the caller who wants the reader itself. |

Rows go through the same compiled mappers as a query: classes, records,
structs, nullable and enum members, columns matched to members by name. A file
is opened when the read starts and closed when it ends or is left, also when
mapping throws. A stream you pass is closed with it, unless it is given as
`Csv.From(stream, leaveOpen: true)`. `StreamAsync` and `MapAllAsync` never read
the stream synchronously, header included, so they can read a request body.

`Csv.File(path).Open()` and `Csv.From(stream).Open()` (and `OpenAsync`) give a
`CsvReader`, which is a `DbDataReader`: forward only, one row at a time, with
the column names from the header. Anything that takes a reader takes it:
`BulkInsert`, `Mapper<T>.MapAll`, your own loop. The reader is yours to dispose.

A file that is a join (an order on each of its lines) is folded as it is read
by `Stream` when `T` has a collection member: each order is handed out when the
rows of the next one begin. The rows of one order must come together, and one
key is kept for each order handed out, so that one whose rows come apart is
found; see [Folding as the rows come](folding.md#folding-as-the-rows-come).
`Mapper<Order>.MapAll(Csv.File(path))` reads the whole file first and takes the
rows in any order.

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
`Mapper.AddConversion`, is used in place of the built-in reading for that
type.

## Bulk insert

`BulkInsert(table, rows)` writes every row and returns how many. The rows are
a CSV file (`Csv.File(path)`, `Csv.From(stream)`, opened and closed by the
call), a reader (another query) or any sequence of objects.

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
  PostgreSQL, MySQL and SQLite. A deadlock on MySQL is the exception: it
  [ends the transaction](#provider-notes). On .NET Framework any other provider
  has savepoints when its transaction has public `Save` and `Rollback` methods
  that take a name. A provider without savepoints leaves the rows written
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
| MySQL (`MySqlConnector`, and any other provider whose connection class has `MySql` in its name) | Inserts of many rows each, up to 1,024, in one transaction |
| Any other (SQLite, ...) | One prepared insert, run once per row in one transaction |

The library has no dependency on a provider: the provider's bulk interface
is found on the connection it is given. A class that wraps a connection (a
profiler's) is written with one insert per row; behind such a wrapper
PostgreSQL does not say which columns are serial, so an id column in the rows
is written as given, and MySQL does not say which are generated, so it refuses
rows that have a value for one.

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
- **MySQL**, tested on version 8.4. Tables of an engine without transactions
  (MyISAM) keep the rows written before a failure. With `keepIdentity: true` an
  id of 0 still gets the next number, unless the session's `sql_mode` has
  `NO_AUTO_VALUE_ON_ZERO`. Where strict mode is off, a null for a `not null`
  column is written as that type's zero or empty text: the server does so in an
  insert of several rows, and refuses it only in a row that goes alone. A
  `DateTime` is written as the clock time it holds, whatever its kind, unless
  MySqlConnector's `DateTimeKind` setting refuses that kind, and a
  `DateTimeOffset` as its time in UTC. A `Guid`
  goes into a `binary(16)` as `Guid.ToByteArray` gives it, or in the order that
  the provider's setting for GUIDs says. `LOAD DATA` is not used, so
  `local_infile` can stay off. A row must fit the server's `max_allowed_packet`.
  - **A deadlock ends your transaction.** The server undoes all of it, the work
    before the insert too, and what you run after that with the same transaction
    object is in no transaction: it stays after a `Rollback`. After error 1213
    begin the transaction again.
  - Inside a `TransactionScope` the rows belong to the scope's transaction, and
    a failed insert takes back only its own. A transaction begun with a statement
    (`start transaction`) is not known to the provider: the insert begins its
    own, and MySQL then commits yours. Use `BeginTransaction`, and pass it.
  - A number goes into a `tinyint(1)` as the number it is, a `bool` as 1 or 0.
    A field of a file must be a `bool` there: `true`, not `5`.
  - Through a view, an `auto_increment` column is left to the database as in the
    table, but the server does not say which columns are generated: it refuses
    rows that have a value for one.
  - The inserts are prepared, 11 at most for a table and its columns, and
    MySqlConnector keeps them prepared for as long as the connection is open.
    They count towards the server's `max_prepared_stmt_count`, 16,382 by default
    for all its connections together.
- **SQLite** reports only `integer`, `real`, `text` and `blob` columns with a
  type. A column declared with another standard name (`boolean`, `numeric`,
  `datetime`, `date`, `uuid`) is written as that type, as an insert with a
  parameter of that type would: a `bool` as 1 or 0, a `datetime` as
  `2026-03-01 14:30:00`, a `date` as `2026-03-01`.
