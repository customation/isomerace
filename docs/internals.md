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
holds for rows, flat objects and dictionaries. A streamed fold runs the same
compiled step as a buffered one. Only the state of the run differs: it
finishes a parent when another key comes, forgets what it held of it, and
keeps the keys of the parents handed out. The abstraction exists only while a mapper is generated: the IL for a reader is
what a generator written for readers alone would produce, and measures the same.

## Sources of your own

A `Source<TItem>` written by a caller sits on the same contract as the built-in
sources. For each compilation the engine makes a `UserSource<TItem>`, a
`MapSource` that holds the caller's source and answers `Find` with a
`UserValue<TItem>`: one `SourceValue` that wraps what the caller described
(`Of` or `Try`, `Unless`, `Or`, `At`) and what the planner asked for on top of
it (`As`: a conversion, a nested method, an element method). A value is
equal to another that wraps an equal description and the same step, which
the planner needs to know that two finds are one value.

The value emits the read as a direct call where the delegate's method can be
called directly (a static method, a method of an object, an extension method
closed over its first argument), and as a call of `Invoke` on the delegate,
held as a constant, for any other. Nothing is looked up for each value.

A user source has a failure reporter: a static method, so the source it hands
a failure to is the compiled method's second constant (`MapSource.ReporterState`).
A nested object's or an element's method is made with the outer one, and one
whose type is being compiled further out is looked up when it is first used.
Methods are kept in the `Source<TItem>` instance, one for each target type and
kind, and made under a lock that a cache hit does not take.

A registered source is one more way `MapSources.For` answers: a type with a
registration is read through a fresh `UserSource<TItem>` for each compilation.
Everything else that asks what a type is as a source agrees: a registered
type is not a sequence (`Routes`), not a dictionary read by key (`KeyedFolds`),
not a collection to map element by element (`CollectionMaps`), and not a
source kind. Folding and streaming a user source run the compiled step of
the fold, as for rows. [Your own sources](sources.md) describes it from outside.

## Targets

A `Target<TWriter, TName>` sits on the same contract, read the other way. What
a source says about its values is consulted for writing too: `MapSource.Named`
lists the values of a source with their names (the readable members of an
object, the columns of a row, the keys of a dictionary, the names of a user
source), and `Inside` gives the values inside a member that is an object, for
writing it flat.

A plan is made first, as data (`WritePlan`): for each value, how it is written
(a put, a conversion then a put, a run-time class, a call of another method,
flattened, left out). `WritePlanner` makes it by the rules in
[Writing to targets](targets.md#how-a-value-is-written). `Names` and
`Unwritten` are answered from the plan, not from a second walk. A value is read
into a local through the planner's own `Read`, so a conversion is the one a
mapper uses. `PlanEmitter` writes the plan down as IL, with the `Emitter`'s own
way of reading a value and of reporting a failure.

The registrations are held as delegates in the target and called like a
source's reads: directly where the method can be called directly, through
`Invoke` on a constant otherwise. A name is made by the name function when the
method is compiled and is a constant, in a typed holder for a struct, so that
it is read with a field load and not unboxed.

The compiled methods are kept in a table in the target, one for each source
type and for named or element use, made under a lock that a hit does not
take. A type that contains itself is looked up as it is first reached, and
methods are published only when the outermost compile succeeded. A nested
object, a collection, a dictionary and an object met at run time are written
through methods held in the target, never through a mapper. The one place that
asks whether a type is a source kind is `WriteKinds`.

A row, a table or a reader plugs in as a source kind for writing, as it does
for mapping: the kind finds the method for the columns in front of it, kept in
the target with the lookup of `RowMappers<T>` (a hit compares the columns and
takes no lock; at most 128 shapes of each kind). Each shape is compiled by its
own table, built as for a source that is not registered. A source that is not
registered is written by a table of its own, so that an item inside an item is
read through the same source and nothing is shared with the registry.

## The builds

The library is built three times: for .NET 8, for .NET 10 and for .NET
Standard 2.0, which .NET Framework 4.6.2 to 4.8.1, Mono and Unity load. The
source is the same but for the few places where a runtime has something
another lacks. Most of those are stand-ins in `Compatibility/`: classes and
extension members that supply what .NET Standard 2.0 lacks (`Index`, `Range`,
`ArgumentNullException.ThrowIfNull`, nullable attributes, `Lock` before .NET
9), so that the call sites do not change. All of the files there but
`Lock.cs` are compiled only for .NET Standard 2.0; `Lock.cs` is compiled for
every runtime before .NET 9. The rest is marked `#if NETSTANDARD2_0` (or
`#if NET10_0_OR_GREATER`) at the line. The .NET Standard build takes a few
Microsoft packages; the other two take none.

The rule is that every build gives the same results, with the same exceptions
and messages; only speed and memory may differ. The exceptions to it are
listed below, together with what the .NET Standard build lacks.

What the .NET Standard build does differently:

- No `DateOnly` or `TimeOnly`: the old runtime has none.
- CSV is read without vector instructions. Whole numbers, plain decimals and
  ISO 8601 dates are still read from the bytes; floats, GUIDs, time spans,
  dates in other forms and numbers over 18 digits go through strings on the
  way, which is slower and allocates.
- A `float` or `double` is read from text by the runtime's own parser, which
  on .NET Framework can be one step off in the last digit of a long digit
  string. Written as text it is the shortest text that reads back as the same
  value, as on .NET 8; where the framework's parser does not read that text
  back, a longer one is written. Overflow, `-0`, NaN and infinity are the same.
- Async disposal and the async transaction steps (begin, commit, roll back,
  savepoints) run synchronously: the old runtime's base classes have no
  async forms of them.
- A bulk insert inside your transaction uses a savepoint when the provider's
  transaction has public `Save` and `Rollback` methods that take a name (and
  `Release`, where it has one). SQL Server's, PostgreSQL's and SQLite's do.
- A SQLite column declared `date` takes a `DateTime` as a day and any other
  source as it is. On .NET 8 other sources are parsed as a date or refused.
- Text converts to a type when the type has a public static
  `Parse(string, IFormatProvider)`. On .NET 8 it is when the type implements
  `IParsable<T>`, so `IntPtr`, `UIntPtr` and `Complex` do not convert from
  text on .NET Standard.
- Tested on .NET Framework 4.8 only. A project on 4.6.2 to 4.7.1 with
  `packages.config` may need binding redirects and the `netstandard` facade,
  which SDK-style projects get by themselves.

## Running the tests

The tests are built for .NET 8 and .NET 10, and on Windows for .NET Framework
4.8, which runs the .NET Standard build. Each runs on its own runtime, so all
must be installed; `-f net8.0`, `-f net10.0` or `-f net48` runs one.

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
