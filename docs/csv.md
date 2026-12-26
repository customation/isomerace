# CSV files and bulk insert

```csharp
using IsomerAce.Data;

// A file straight into a table. Nothing is held in memory.
long rows = connection.BulkInsert("Orders", Csv.File("orders.csv"));

// The two halves on their own.
foreach (Order order in Mapper<Order>.Stream(Csv.File("orders.csv"))) { ... }   // a file as objects, one at a time
long written = connection.BulkInsert("Orders", orders);                         // objects into a table
long copied = target.BulkInsert("Orders", source.ExecuteReader(sql));           // one database into another

// And out again: objects, a reader or a table to a file.
Mapper.WriteAll(orders, Csv.ToFile("orders.csv"));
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

## Writing a CSV file

`Csv` also says where CSV goes: hand `Csv.ToText()`, `Csv.ToUtf8()`,
`Csv.To(stream)`, `Csv.To(bufferWriter)` or `Csv.ToFile(path)` to `Mapper.Write`,
`Mapper.WriteAll` or `Mapper.WriteAllAsync`.

```csharp
string csv = Mapper.WriteAll(products, Csv.ToText());                    // a header and a line for each
byte[] utf8 = Mapper.WriteAll(products, Csv.ToUtf8());
long rows = Mapper.WriteAll(products, Csv.ToFile("products.csv"));       // gives the number of rows
Mapper.WriteAll(reader, Csv.To(stream));                                 // a reader, a table, a list, dictionaries
Mapper.Write(product, Csv.ToText());                                     // a header and one line

// A query to a response or a file, without blocking and without holding the result.
await Mapper.WriteAllAsync(reader, Csv.To(response.Body), cancellationToken);
await Mapper.WriteAllAsync(connection.QueryUnbufferedAsync<Product>(sql), Csv.ToFile("products.csv"), cancellationToken);

// The same options write it and read it back.
CsvOptions options = new() { Delimiter = ';' };
Mapper.WriteAll(products, Csv.ToFile("products.csv", options));
List<Product> same = Mapper<Product>.MapAll(Csv.File("products.csv", options));
```

Except where a line below says otherwise, what is written is read back equal by the same
options.

**The columns**

- **The columns are the members of the object**, the columns of the reader or the
  table, or the keys of the dictionary, in their own order. The first of several
  dictionaries says the order for all.
- **A value is under its own name.** A row that has the names of the header in
  another order is written in the header's.
- **An object is written as the type it is declared as**, and one declared as `object`
  as the class it is. What a derived class adds is not in the file.
- **An object inside an object is written in its place**, as `AddressCity`, up to
  four objects deep, the item counted; a deeper one is left out. It is read back into `Address`: a class
  or a struct, with setters or a constructor ([Rows](rows.md)). An `Address` that is
  null, or that holds nothing but nulls, is read back as null.
- **Two members that flatten to one name are refused.** `Address.City` beside a member
  `AddressCity` would be two columns named `AddressCity`, whatever the case: an
  `InvalidOperationException` names both members and the column. With `Columns` you
  give the names, and both are written.
- **Two columns can have one name**, or names that differ in case alone, where the
  source has them so: `City` and `city` of one object, or a reader with `Id` twice.
- **A collection inside an item is left out**, and so is a `byte[]`, unless a
  conversion of it to text is registered with `Mapper.AddConversion`.
- **A single value is a row of one field** (a number, a text, a `Uri`) where
  `Columns` has one name, or `HasHeader` is false and there are no `Columns`.
  `Mapper<int>.MapAll` reads a list of `int` back.

**The header**

- **The header is the first line** unless `HasHeader = false`. `Columns` replaces its
  names and must have one for each column.
- **A list without rows gives the header alone** where its type, its reader or its table
  says the names, or `Columns` does. An empty list of dictionaries without
  `Columns` gives nothing.
- **A file without a header is read back into objects with `Columns`**, which say what
  its columns are.

**The fields**

- **Every line ends with CRLF**, the last one too.
- **Quotes are written only where they are needed**: around a text that holds the
  delimiter, a quote or a line end. A quote inside is doubled.
- **Null is an empty field**, and the empty string is `""`.
- **UTF-8 is written without a byte order mark.** `CsvOptions.Encoding` names another
  encoding, and its mark is written if it has one: `Encoding = Encoding.UTF8` writes
  the mark. `ToText` does not look at the encoding; `ToUtf8` and
  `To(bufferWriter)` take no other than UTF-8.

**The values** are in the invariant culture.

- **Numbers have the digits it takes to read the same number back.** `bool` is
  `true` or `false`; an enum is its name.
- **Dates are ISO 8601**, with a fraction where there is one. UTC ends in `Z`, a
  local time and a `DateTimeOffset` have the offset, and a `DateTime` of no kind
  has nothing.
- **A `Uri`, a `Version`, an `IPAddress`, a `Rune` and a `BigInteger` are their
  text**, and so is a value of a class derived from one. A member declared as the
  derived class is read back through its constructor that takes the text, without what the class adds
  ([a class without one](rows.md) needs a registered conversion). A `Uri` keeps the
  text it was made from.
- **A type of your own that formats itself is its text** (`IFormattable`) where it is
  read from text by its own `Parse`.
- **A text that starts with `=` is written as it is.** A spreadsheet may take it for
  a formula: check text from someone you do not trust before you write it.

**Refused**, with an `InvalidOperationException` that names the row:

- **A null item.**
- **An item that is itself a collection**, as in a list of lists: a row holds no
  collection, and its elements as rows of their own would lose which list they are in.
- **A single value without a name**: one in a file with a header and no `Columns`, and one
  where `Columns` has more than one name.
- **A row that lacks a name of the header, or has one more.** The message has the name.
  A member or a column declared as `object` has its place in the header before its
  value is known: a row with a collection or an object in one lacks that name.
- **A null in a file of one column.** It would be an empty line, which the reader
  skips.
- **A character that the encoding does not have**, such as `€` in Latin-1. It is not
  replaced: a stand-in can be a quote or the delimiter.
- **A text that is not valid UTF-16**, in a row or in the header: half of a surrogate
  pair is a character in no encoding. The message says which character of it.
- **Bytes that are not UTF-8**, from a type of your own that writes itself.

**The stream and the file**

- **`Csv.To(stream)` leaves the stream open.** What is written is sent on whenever
  it has grown to about 16 KB.
- **`Mapper.WriteAllAsync` makes no synchronous write or flush**, the header and the
  end included, and sends on between rows whatever the rows come from: a reader,
  a sequence, a `DataTable`, its `Rows` or `source.Items(...)`.
- **`Csv.ToFile(path)` replaces the file and closes it.** If the write fails, or is
  cancelled, the file is deleted: half of one looks like a whole one. The file is
  opened when the first row is whole and the encoding has its characters and the
  header's, so a call that fails before that leaves the file that is there.

**What the values cost.** A row of numbers, dates and texts allocates nothing, with these
exceptions:

- **A type of your own that cannot format itself into a buffer of UTF-8** takes a string
  for each value.
- **On .NET 8 a `BigInteger` of more than 127 bits** takes what the runtime needs to make
  its digits.
- **On .NET Framework a `BigInteger`, a `Version` and an `IPAddress`** take a string for
  each value.
- **On .NET Framework some `double` values** take a string, to check that the framework
  reads their digits back: about one in sixty of random values between 0 and 1000, and
  most of those nearer to zero than 1E-30.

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
