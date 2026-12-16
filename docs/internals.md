# How it is built

One engine, in three parts.

- **The plan** (`Planner`) decides what a target is made from: which
  constructor, which value for each member, which conversion, which nested
  objects. It knows nothing about where values come from.
- **Sources** (`MapSource`) say which values exist and emit the code that
  reads one: a column behind `IsDBNull`, a member behind a null check on its
  owner, a key behind `TryGetValue`. A source can be general or tuned.
  `RecordSource` reads any `IDataRecord` through the interface; `ReaderSource`
  does the same for one reader class with calls bound to that class. The tests
  hold them to identical results, so a tuned source can only be faster.
- **Back ends** write a plan down: as IL (`PlanEmitter`) for the compiled
  mappers, as an expression tree (`PlanExpressions`) for query providers.
  Both need a JIT. The plan is built so that a third back end could write it
  down as C# at compile time, which is what Native AOT would take.

A source whose type does not say its shape (a row, a table, a reader) plugs in
as a source kind. The database layer registers its kinds when the library
loads; each finds the compiled method for the columns in front of it. That is
how `Mapper<T>` serves rows and objects alike without the engine knowing about
databases.

A CSV file is one more reader. `CsvReader` is a `DbDataReader` whose fields
are text; the reader source asks it for each field as the type the member
wants, so a number is read from the bytes of the file with no string in
between. A bulk insert turns that round: `ObjectReader<T>` presents objects as
a reader, and one reader per destination column converts each value to the
column's type with the same compiled conversions a query uses.

So a rule is written once and holds for rows, objects, dictionaries and
queries, and a new source works with everything the engine already does.
Folding many items into fewer objects is such a rule: written once, it
holds for rows, flat objects and dictionaries. The abstraction exists only while a mapper is generated: the IL for a reader is
what a generator written for readers alone would produce, and measures the same.

## Running the tests

`dotnet test Customation.IsomerAce.slnx` runs everything. The unit tests need
nothing but the SDK. The server tests are in
`Customation.IsomerAce.IntegrationTests`, and fail without their servers.
They work in temporary tables; the few that need a real table (a trigger
cannot sit on a temporary one, and a second connection cannot see it) make it
in the database they are given and drop it again. One test waits out SQL Server's 30-second bulk copy limit and
runs only when `ISOMERACE_SLOW_TESTS` is `1`. A few copy from one server to
the other; where only one is there, `ISOMERACE_ONE_SERVER=1` skips them.

- SQL Server: `ISOMERACE_SQLSERVER`, default the local default instance with Windows authentication.
- PostgreSQL: `ISOMERACE_POSTGRES`, default a local database, user and password all named `isomerace`.

On GitHub, `.github/workflows/ci.yml` runs all of it on every push and pull
request, with PostgreSQL and SQL Server started as containers beside the jobs.
The SQL Server job runs only where the repository variable
`ACCEPT_MSSQL_EULA` is `Y`: starting that container accepts Microsoft's
licence terms for it, which is for the owner of a repository or fork to do.

## Releasing

`.github/workflows/release.yml` runs on a tag `v<major>.<minor>` (or by hand):
the whole of CI first, then build, sign the assembly, pack, sign the package,
verify both signatures on the package itself, and push to nuget.org. The
version is the major and minor from the project file with the run number as
the patch. Signing is by SSL.com eSigner through `build/sign-with-esigner.ps1`;
what the workflow needs set up is listed at its top.

[Back to the README](../README.md)
