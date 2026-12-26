# Measurements

BenchmarkDotNet short runs, .NET 10, i9-11900K. `dotnet run -c Release --project IsomerAce.Benchmarks -- --filter *`

Rows, against hand-written code and Dapper 2.1, on each provider:

| Case | Hand-written | This library | Dapper 2.1 |
|---|---:|---:|---:|
| Map 1,000 rows, in-memory reader | 15 µs, 133 KB | 18 µs, 133 KB | 74 µs, 344 KB |
| SQLite, query 1,000 rows | 2.14 ms, 734 KB | 2.22 ms, 736 KB | 2.34 ms, 947 KB |
| SQLite, one row by parameter | 11.6 µs, 1.7 KB | 13.9 µs, 3.4 KB | 14.3 µs, 3.7 KB |
| SQL Server, query 1,000 rows | 1.76 ms, 614 KB | 1.73 ms, 614 KB | 1.87 ms, 825 KB |
| SQL Server, one row by parameter | 85 µs, 6.07 KB | 73 µs, 6.09 KB | 76 µs, 6.39 KB |
| PostgreSQL, query 1,000 rows | 1.00 ms, 610 KB | 1.00 ms, 610 KB | 1.03 ms, 821 KB |
| PostgreSQL, one row by parameter | 119 µs, 1.95 KB | 115 µs, 1.46 KB | 114 µs, 1.76 KB |

A join folded into parents with their children, on SQLite: about 1,000 rows
into orders that each hold their lines. The hand-written loop relies on sorted
rows and reads an order only on its first row. Dapper is used the usual way,
with a dictionary in the mapping function; EF Core with `Include`, untracked.

| Lines per order | Hand-written | This library | Dapper 2.1 | EF Core 10 |
|---|---:|---:|---:|---:|
| 1 | 1.34 ms, 274 KB | 1.45 ms, 291 KB | 1.51 ms, 476 KB | 4.82 ms, 1,650 KB |
| 5 | 1.00 ms, 141 KB | 1.22 ms, 146 KB | 1.43 ms, 366 KB | 3.21 ms, 661 KB |
| 25 | 0.97 ms, 114 KB | 1.23 ms, 116 KB | 1.45 ms, 341 KB | 2.90 ms, 462 KB |

With rows that do not come together this library takes up to 5 % longer, which
is less than these runs can tell apart.

The same fold with no database: 1,000 flat items in memory into 200 orders
with five lines each. The hand-written loops rely on the items of an order
coming together; the LINQ query groups by the order's id and builds each
order from its group.

| Source | Hand-written | This library | LINQ `GroupBy` |
|---|---:|---:|---:|
| Flat objects | 15 µs, 85 KB | 18 µs, 88 KB | 38 µs, 154 KB |
| Dictionaries | 36 µs, 85 KB | 64 µs, 108 KB | |

A dictionary costs a lookup by name for every value. Its values say what they
are only when read, so the library cannot rely on the keys coming in order as
it does for typed keys, and keeps a lookup of the orders: that is the
difference to the hand-written loop, which assumes the order.

Rows on SQLite, against the other well-known libraries (one run, same connection, same SQL;
Entity Framework Core runs a LINQ query without change tracking):

| Library | Query 1,000 rows | One row by parameter |
|---|---:|---:|
| Hand-written | 2.14 ms, 734 KB | 11.6 µs, 1.69 KB |
| **This library** | 2.22 ms, 736 KB | 13.9 µs, 3.35 KB |
| linq2db 6.6 | 2.26 ms, 735 KB | 12.4 µs, 2.44 KB |
| RepoDb 1.17 | 2.27 ms, 736 KB | 14.6 µs, 3.52 KB |
| Dapper 2.1 | 2.34 ms, 947 KB | 14.3 µs, 3.65 KB |
| EF Core 10 | 2.39 ms, 988 KB | 33.8 µs, 8.76 KB |
| PetaPoco 6.0 | 2.82 ms, 1,111 KB | 14.5 µs, 3.62 KB |

Objects (one run):

| Case | Hand-written | This library | Mapperly 4.3 | Mapster 10.0 | AutoMapper 14 |
|---|---:|---:|---:|---:|---:|
| Flat object, 10 members | 8.4 ns | 9.5 ns | 8.8 ns | 11 ns | 43 ns |
| Same, source type known at run time | | 17 ns | | | 44 ns |
| Invoice: flattened customer, 5 lines | 42 ns, 392 B | 52 ns, 392 B | 44 ns, 392 B | 50 ns, 392 B | 114 ns, 472 B |
| Invoice back from its flattened form | 55 ns, 520 B | 64 ns, 520 B | 56 ns, 520 B | 58 ns, 520 B | 131 ns, 600 B |
| Six shapes of two derived classes | 62 ns, 296 B | 88 ns, 296 B | 74 ns, 296 B | 91 ns, 296 B | 349 ns, 368 B |
| Team with five members pointing back at it | 40 ns, 288 B | 153 ns, 288 B | 732 ns, 1,520 B | 380 ns, 936 B | 626 ns, 960 B |

Reading a CSV file: 100,000 rows of six columns (an integer, a name, a
decimal, a date, a boolean and a GUID; one name in ten quoted, with a comma
and a doubled quote) into objects, from memory:

| | Time | Memory |
|---|---:|---:|
| Hand-written: `ReadLine` and a split that knows quotes | 54 ms | 96 MB |
| **This library**, `Mapper<T>.Stream(Csv.File(path))` | 18 ms | 12 MB |
| **This library**, the reader and its typed getters | 15 ms | 12 MB |
| Sylvan.Data.Csv 1.4 | 17 ms | 12 MB |
| CsvHelper 34.1 | 22 ms | 12 MB |
| Sep 0.19 | 28 ms | 12 MB |

The 12 MB is the objects and their names; no library allocates beyond them.
The hand-written code and Sep read the date with .NET's general parser, which
is most of Sep's distance and about a quarter of the hand-written code's; this
library and Sylvan read ISO 8601 themselves.

Writing a CSV file: 100,000 objects with the same six members, to memory that
is used again:

| | Time | Memory |
|---|---:|---:|
| Hand-written: `StreamWriter`, a string for each value | 21 ms | 23 MB |
| Hand-written: `StreamWriter`, values formatted on the stack | 18 ms | 0.8 MB |
| **This library**, `Mapper.WriteAll(rows, Csv.To(stream))` | 12 ms | 0.2 KB |
| CsvHelper 34.1 | 10 ms | 0.4 KB |
| Sep 0.19 | 34 ms | 7 KB |

The same rows from a data reader, which is what Sylvan writes: this library
13 ms and 0.3 KB, Sylvan.Data.Csv 1.4 12 ms and 114 KB. This library and
CsvHelper write UTF-8 at once, where the others write characters that are
encoded after. The files hold the same values and are not the same bytes: CsvHelper
writes seven decimals of a second and `True`, 8 % more in all; Sylvan writes `True`
and ends lines with LF, 1 % less; the others write the same file as this library.

Writing 10,000 rows of five columns to a table, from objects and straight from
a CSV file:

| | SQLite, in memory | SQL Server | PostgreSQL |
|---|---:|---:|---:|
| Hand-written | 14 ms, 7.5 MB | 17 ms, 7.6 MB | 17 ms, 0.5 MB |
| **This library**, objects | 18 ms, 7.8 MB | 12 ms, 1.4 MB | 17 ms, 0.5 MB |
| **This library**, CSV file to table | 17 ms, 8.3 MB | 11 ms, 1.9 MB | 17 ms, 0.9 MB |
| Dapper 2.1, `Execute` with a list | 25 ms, 21 MB | 798 ms, 18 MB | 972 ms, 14 MB |
| EF Core 10, `AddRange` | 140 ms, 84 MB | | |

Hand-written is a prepared insert in one transaction on SQLite, `SqlBulkCopy`
fed from a `DataTable` on SQL Server, and Npgsql's binary import on
PostgreSQL. On SQL Server this library is ahead of it because it streams the
rows where a `DataTable` holds them all. Dapper runs one statement per row,
which on a server is one round trip per row: that is what its server numbers
measure. On SQLite, a Sylvan reader feeding the hand-written insert takes
17 ms for the CSV case.

How to read these. They are short runs of three measurements each, so a
difference under about 15 % is not a result. On that basis this library is
level with linq2db and with RepoDb on rows; on the one-row query linq2db uses
the least memory of the three and is ahead of RepoDb. On objects this library
is level with Mapster. Mapperly is ahead of this library on the invoice (44 ns
against 52 ns) and on the derived classes (74 ns against 88 ns), and level with
it on the flat object and on the way back from the flattened form. On graphs
with cycles this library is 2.5 times faster than Mapster and 4.8 times faster
than Mapperly, and allocates nothing beyond the result. In these runs Dapper,
Entity Framework Core, PetaPoco and AutoMapper took more time or more memory,
as the tables show. Mapperly generates its code at compile time, and so runs
under Native AOT, which this library does not. Each benchmark first checks that
every library returns the same result as the hand-written code. Absolute times
move between runs with what else the machine is doing; compare within a table.

What was measured: Windows 11, .NET SDK 11.0.101 running .NET 10,
BenchmarkDotNet 0.15.8 with its short job, on one desktop machine. The package
versions are in `IsomerAce.Benchmarks.csproj`. AutoMapper is
measured at 14.0.0, its last release under the MIT licence; later versions
were not measured. These are numbers from one machine, not a verdict on any
library: run the benchmarks on your own hardware and workload before choosing.
The product names belong to their owners, and this project is not affiliated
with any of them.

Why rows are cheap: values are read through the reader's typed getters
(`GetInt32`, `GetString`, ...), bound to the reader's own class, so nothing is
boxed and a sealed reader's getters are called directly. On the one-row query
the gap to hand-written code is the check, made on every query, that the
result's columns still match the compiled mapper. Dapper makes the same check.

On SQL Server and PostgreSQL (local instances) the round trip to the server is
nearly all of the time, so the three are level and differ in memory, except for
one row on SQL Server. There the hand-written code took 85 µs, Dapper 76 µs and
this library 73 µs, which puts the hand-written code just over 15 % behind this
library. Its three measurements lie between 78 and 88 µs, and those of Dapper
between 74 and 82 µs.

## Performance regression workloads

These cases cover compilation and workload changes as well as warmed mapping
throughput. Run them from the repository root:

```sh
dotnet run -c Release --project IsomerAce.Benchmarks -- --filter "*JsonStreamingBenchmarks*" "*CompilationBenchmarks*" "*ShapeCacheBenchmarks*" "*ReferenceRetentionBenchmarks*" --job short
```

- **JSON streaming:** 100 or 10,000 objects, each with a 1 KB string, written
  to a counting stream. The baseline uses a caller-owned `Utf8JsonWriter`
  flushed only at the end; the streaming case uses the library's stream
  overload. Both first verify identical output. The cleanup diagnostic in
  the run log reports how many items had been read at the first write and
  the largest write, in addition to the timing and allocation table.
- **Compilation:** one or eight persistent worker threads request the same
  mapper together. The cold case resets the pair outside each measured
  iteration; type metadata is already warm. The cached case includes the
  same worker coordination, to show its overhead. The diagnostic reports
  distinct delegate instances; read it alongside the timing and allocation
  results when evaluating concurrent compilation.
- **Shape caches:** prime 1, 16 or 128 schemas outside each iteration, add
  one new schema, then look up up to 32 recent residents. Mapping and writing
  are measured separately. The 128-schema case crosses the capacity boundary
  and exposes clearing the whole cache rather than evicting one entry.
- **Reference tracking:** prime a preserving map with 1,000 or 100,000
  objects, then measure 128 small maps. A separate case measures repeated
  large maps, including the allocation cost of dropping an oversized table.
  The cleanup diagnostic reports retained dictionary capacity; allocated
  bytes alone do not measure retained memory.

Iteration setup deliberately makes the compilation, shape-cache and
small-after-large cases run once per iteration. Their short samples can be
noisy; use more iterations for throughput conclusions. The unit regressions
also check delivery before enumeration ends, shared compiled delegates,
surviving cache entries, and reference-table cleanup on success and failure.

## Deep copies

A copy of a whole object graph, on the same machine and runtime as above
(BenchmarkDotNet short runs, .NET 10). The four cases: one order with an address
and five lines in a `List<T>`; a list of 1,000 such orders; a team of five
members that each point back at it; an object with a `Dictionary<string, T>` of
100 entries. Each case first checks that every contender gives a graph equal to
the original's and that no object that can change is shared with it.
`dotnet run -c Release --project IsomerAce.Benchmarks -- --job short --filter *DeepCopy*`

| Case | Hand-written | `Mapper<T>.DeepCopy` | DeepCloner 0.10.4 | Mapster 10.0.15 | `JsonSerializer` |
|---|---:|---:|---:|---:|---:|
| One order, an address and 5 lines | 53 ns, 456 B | 129 ns, 424 B | 482 ns, 1,344 B | 66 ns, 456 B | 2.9 µs, 2.3 KB |
| 1,000 such orders in a list | 72 µs, 453 KB | 216 µs, 422 KB | 1.64 ms, 1,163 KB | 84 µs, 453 KB | 2.59 ms, 1,584 KB |
| A team and 5 members that point back at it | 45 ns, 320 B | 109 ns, 312 B | 445 ns, 968 B | 413 ns, 968 B | 3.4 µs, 3.3 KB |
| A dictionary of 100 entries | 1.49 µs, 7.9 KB | 3.63 µs, 7.8 KB | 7.27 µs, 16.0 KB | 3.25 µs, 14.8 KB | 40.4 µs, 36.3 KB |

The hand-written code copies the order, its address and its lines by their
public members, with no table: for the team it builds the members with the new
team as their parent, and for the dictionary it fills a new one. Mapster is
`Adapt` to the same class, with `PreserveReference` set for the team and its
members; `JsonSerializer` is a serialize and a deserialize, with
`ReferenceHandler.Preserve` for the team. DeepCloner is its `DeepClone()`.

`Mapper<T>.DeepCopy` is 2.4 times the hand-written time for the one order, 3.0
times for the list, 2.4 times for the team and 2.4 times for the dictionary.
Its three measurements of the list lie between 178 and 252 µs, so that ratio is
a rough one. It is 2.0 to 7.6 times faster than DeepCloner, ahead of Mapster on
the team and level with it on the dictionary. Mapster is ahead of it on the one
order (66 ns against 129 ns) and on the list (84 µs against 216 µs), where it
takes 1.2 times the hand-written time: it compiles a mapping that knows its two
classes and keeps no table of what it has copied, which `Mapper<T>.DeepCopy`
does to keep sharing and cycles for any class it meets. These are short runs of
three measurements each, so a difference under about 15 % is not a result.

## JSON

Against `JsonSerializer` of .NET 10, on the same machine: 1,000 orders that
each hold an address, an enum and up to three lines, 196 KB of JSON. These are
not BenchmarkDotNet runs: a console program that uses the package as a caller
does. One run takes the best of 15 rounds of 100 calls each after a warm-up, and
the tables hold the median of three runs, with the bytes allocated for one call
(1 KB is 1,000 bytes in this section, 1,024 in the others). Every case first checks that both give the same
objects, or the same bytes.

| Writing 1,000 orders | `JsonSerializer` | Source-generated | This library |
|---|---:|---:|---:|
| To a `Utf8JsonWriter` over a reused buffer | 432 µs, 312 B | 306 µs, 0 B | 281 µs, 0 B |
| To a new `byte[]` | 455 µs, 197 KB | | 307 µs, 196 KB |
| To a new `string` | 495 µs, 393 KB | | 339 µs, 393 KB |

| Reading 1,000 orders | `JsonSerializer` | This library |
|---|---:|---:|
| From UTF-8 bytes, names as the members | 786 µs, 448 KB | 577 µs, 447 KB |
| From UTF-8 bytes, names in camel case | 820 µs, 448 KB | 586 µs, 447 KB |
| From a `string` | 816 µs, 448 KB | 600 µs, 447 KB |
| From a stream, one order at a time | 989 µs, 434 KB | 937 µs, 431 KB |
| From the elements of a parsed `JsonDocument` | 819 µs, 902 KB | 553 µs, 418 KB |
| 1,000 objects of 20 members, from bytes | 995 µs, 376 KB | 842 µs, 376 KB |

Writing is ahead of the serializer and level with its source generator.
Reading text or bytes is ahead of it as well, at about three quarters of its time for
these orders and 0.85 for wide objects, and a stream is read in 0.95 of the
time of `DeserializeAsyncEnumerable`: the library reads straight from a
`Utf8JsonReader`, member by member into locals, and makes no `JsonDocument`.
The elements of a parsed document are read from the document: where they are
there already, the library takes 553 µs, `JsonSerializer` 819 µs and
hand-written code over the same elements 408 µs.

[Back to the README](../README.md)
