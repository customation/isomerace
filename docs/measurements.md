# Measurements

BenchmarkDotNet short runs, .NET 10, i9-11900K. `dotnet run -c Release --project IsomerAce.Benchmarks -- --filter *`

Rows, against hand-written code and Dapper 2.1, on each provider:

| Case | Hand-written | This library | Dapper 2.1 |
|---|---:|---:|---:|
| Map 1,000 rows, in-memory reader | 15 µs, 133 KB | 17 µs, 133 KB | 73 µs, 344 KB |
| SQLite, query 1,000 rows | 2.00 ms, 734 KB | 2.16 ms, 736 KB | 2.28 ms, 947 KB |
| SQLite, one row by parameter | 12.3 µs, 1.7 KB | 12.8 µs, 3.4 KB | 13.6 µs, 3.7 KB |
| SQL Server, query 1,000 rows | 1.65 ms, 614 KB | 1.65 ms, 614 KB | 1.67 ms, 825 KB |
| SQL Server, one row by parameter | ~70 µs, 6.07 KB | ~70 µs, 6.09 KB | ~70 µs, 6.39 KB |
| PostgreSQL, query 1,000 rows | 0.99 ms, 610 KB | 0.99 ms, 610 KB | 0.98 ms, 821 KB |
| PostgreSQL, one row by parameter | 110 µs, 1.95 KB | 111 µs, 1.46 KB | 110 µs, 1.76 KB |

A join folded into parents with their children, on SQLite: about 1,000 rows
into orders that each hold their lines. The hand-written loop relies on sorted
rows and reads an order only on its first row. Dapper is used the usual way,
with a dictionary in the mapping function; EF Core with `Include`, untracked.

| Lines per order | Hand-written | This library | Dapper 2.1 | EF Core 10 |
|---|---:|---:|---:|---:|
| 1 | 1.10 ms, 274 KB | 1.39 ms, 291 KB | 1.45 ms, 476 KB | 4.80 ms, 1,650 KB |
| 5 | 0.95 ms, 141 KB | 1.18 ms, 146 KB | 1.35 ms, 366 KB | 3.03 ms, 661 KB |
| 25 | 0.96 ms, 114 KB | 1.12 ms, 116 KB | 1.35 ms, 341 KB | 2.68 ms, 462 KB |

With rows that do not come together this library takes 4 to 7 % longer.

The same fold with no database: 1,000 flat items in memory into 200 orders
with five lines each. The hand-written loops rely on the items of an order
coming together; the LINQ query groups by the order's id and builds each
order from its group.

| Source | Hand-written | This library | LINQ `GroupBy` |
|---|---:|---:|---:|
| Flat objects | 14 µs, 85 KB | 16 µs, 88 KB | 35 µs, 154 KB |
| Dictionaries | 34 µs, 85 KB | 59 µs, 108 KB | |

A dictionary costs a lookup by name for every value. Its values say what they
are only when read, so the library cannot rely on the keys coming in order as
it does for typed keys, and keeps a lookup of the orders: that is the
difference to the hand-written loop, which assumes the order.

Rows on SQLite, against the other well-known libraries (one run, same connection, same SQL;
Entity Framework Core runs a LINQ query without change tracking):

| Library | Query 1,000 rows | One row by parameter |
|---|---:|---:|
| Hand-written | 2.00 ms, 734 KB | 12.3 µs, 1.69 KB |
| **This library** | 2.16 ms, 736 KB | 12.8 µs, 3.35 KB |
| linq2db 6.6 | 2.15 ms, 735 KB | 11.9 µs, 2.44 KB |
| RepoDb 1.17 | 2.18 ms, 736 KB | 13.7 µs, 3.52 KB |
| Dapper 2.1 | 2.28 ms, 947 KB | 13.6 µs, 3.65 KB |
| EF Core 10 | 2.24 ms, 988 KB | 31.0 µs, 8.76 KB |
| PetaPoco 6.0 | 2.71 ms, 1,111 KB | 13.7 µs, 3.62 KB |

Objects (one run):

| Case | Hand-written | This library | Mapperly 4.3 | Mapster 10.0 | AutoMapper 14 |
|---|---:|---:|---:|---:|---:|
| Flat object, 10 members | 8.2 ns | 9.4 ns | 8.0 ns | 9.6 ns | 40 ns |
| Same, source type known at run time | | 17 ns | | | 45 ns |
| Invoice: flattened customer, 5 lines | 48 ns, 392 B | 56 ns, 392 B | 48 ns, 392 B | 49 ns, 392 B | 117 ns, 472 B |
| Invoice back from its flattened form | 58 ns, 520 B | 63 ns, 520 B | 64 ns, 520 B | 62 ns, 520 B | 128 ns, 600 B |
| Six shapes of two derived classes | 63 ns, 296 B | 82 ns, 296 B | 74 ns, 296 B | 89 ns, 296 B | 404 ns, 368 B |
| Team with five members pointing back at it | 38 ns, 288 B | 165 ns, 288 B | 715 ns, 1,520 B | 380 ns, 936 B | 660 ns, 960 B |

Reading a CSV file: 100,000 rows of six columns (an integer, a name, a
decimal, a date, a boolean and a GUID; one name in ten quoted, with a comma
and a doubled quote) into objects, from memory:

| | Time | Memory |
|---|---:|---:|
| Hand-written: `ReadLine` and a split that knows quotes | 51 ms | 96 MB |
| **This library**, `Mapper<T>.Stream(Csv.File(path))` | 17 ms | 12 MB |
| **This library**, the reader and its typed getters | 16 ms | 12 MB |
| Sylvan.Data.Csv 1.4 | 16 ms | 12 MB |
| CsvHelper 34.1 | 21 ms | 12 MB |
| Sep 0.19 | 26 ms | 12 MB |

The 12 MB is the objects and their names; no library allocates beyond them.
The hand-written code and Sep read the date with .NET's general parser, which
is most of their distance; this library and Sylvan read ISO 8601 themselves.

Writing 10,000 rows of five columns to a table, from objects and straight from
a CSV file:

| | SQLite, in memory | SQL Server | PostgreSQL |
|---|---:|---:|---:|
| Hand-written | 14 ms, 7.5 MB | 17 ms, 7.6 MB | 16 ms, 0.5 MB |
| **This library**, objects | 16 ms, 7.8 MB | 11 ms, 1.4 MB | 18 ms, 0.5 MB |
| **This library**, CSV file to table | 17 ms, 8.3 MB | 11 ms, 1.9 MB | 17 ms, 1.0 MB |
| Dapper 2.1, `Execute` with a list | 23 ms, 21 MB | 729 ms, 18 MB | 895 ms, 15 MB |
| EF Core 10, `AddRange` | 138 ms, 84 MB | | |

Hand-written is a prepared insert in one transaction on SQLite, `SqlBulkCopy`
fed from a `DataTable` on SQL Server, and Npgsql's binary import on
PostgreSQL. On SQL Server this library is ahead of it because it streams the
rows where a `DataTable` holds them all. Dapper runs one statement per row,
which on a server is one round trip per row: that is what its server numbers
measure. On SQLite, a Sylvan reader feeding the hand-written insert takes
15 ms for the CSV case.

How to read these. They are short runs of three measurements each, so a
difference under about 15 % is not a result. On that basis this library,
linq2db and RepoDb are level on rows, with linq2db using less memory on the
one-row query; and this library, Mapperly and Mapster are level on objects,
except graphs with cycles, where this library is two to four times faster and
allocates nothing beyond the result. In these runs Dapper, Entity Framework
Core, PetaPoco and AutoMapper took more time or more memory, as the tables
show. Mapperly gets there by generating
its code at compile time, and so runs under Native AOT, which this library
does not. Each benchmark first checks that every library returns the same
result as the hand-written code. Absolute times move between runs with what
else the machine is doing; compare within a table.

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
nearly all of the time, so the three are equally fast and differ only in
memory. The one-row times on SQL Server vary between about 68 and 79 µs from
run to run for all three.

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
| One order, an address and 5 lines | 60 ns, 456 B | 132 ns, 424 B | 526 ns, 1,344 B | 74 ns, 456 B | 3.0 µs, 2.3 KB |
| 1,000 such orders in a list | 83 µs, 453 KB | 213 µs, 422 KB | 1.68 ms, 1,163 KB | 85 µs, 453 KB | 2.57 ms, 1,584 KB |
| A team and 5 members that point back at it | 53 ns, 320 B | 120 ns, 312 B | 481 ns, 968 B | 439 ns, 968 B | 3.5 µs, 3.3 KB |
| A dictionary of 100 entries | 1.61 µs, 7.9 KB | 3.88 µs, 7.8 KB | 7.63 µs, 16.0 KB | 3.61 µs, 14.8 KB | 43.5 µs, 36.3 KB |

The hand-written code copies the order, its address and its lines by their
public members, with no table: for the team it builds the members with the new
team as their parent, and for the dictionary it fills a new one. Mapster is
`Adapt` to the same class, with `PreserveReference` set for the team and its
members; `JsonSerializer` is a serialize and a deserialize, with
`ReferenceHandler.Preserve` for the team. DeepCloner is its `DeepClone()`.

`Mapper<T>.DeepCopy` is 2.2 times the hand-written time for the one order, 2.6 times for
the list, 2.3 times for the team and 2.4 times for the dictionary; it is
2.0 to 7.9 times faster than DeepCloner, and ahead of Mapster on the team. Mapster is
ahead of it on the one order (74 ns against 132 ns) and level with the
hand-written code on the list: it compiles a mapping that knows its two classes
and keeps no table of what it has copied, which `Mapper<T>.DeepCopy` does to keep sharing
and cycles for any class it meets. These are short runs of three measurements each, so a
difference under about 15 % is not a result.

## JSON

Against `JsonSerializer` of .NET 10, on the same machine: 1,000 orders that
each hold an address, an enum and up to three lines, 196 KB of JSON. These are
not BenchmarkDotNet runs: a console program that uses the package as a caller
does, the best of 15 rounds of 100 calls each after a warm-up, with the bytes
allocated for one call. Every case first checks that both give the same
objects, or the same bytes.

| Writing 1,000 orders | `JsonSerializer` | Source-generated | This library |
|---|---:|---:|---:|
| To a `Utf8JsonWriter` over a reused buffer | 452 µs, 312 B | 318 µs, 0 B | 302 µs, 0 B |
| To a new `byte[]` | 499 µs, 197 KB | | 338 µs, 196 KB |
| To a new `string` | 530 µs, 393 KB | | 368 µs, 392 KB |

| Reading 1,000 orders | `JsonSerializer` | This library |
|---|---:|---:|
| From UTF-8 bytes, names as the members | 821 µs, 448 KB | 628 µs, 447 KB |
| From UTF-8 bytes, names in camel case | 873 µs, 448 KB | 623 µs, 447 KB |
| From a `string` | 866 µs, 448 KB | 648 µs, 447 KB |
| From a stream, one order at a time | 1,060 µs, 434 KB | 996 µs, 431 KB |
| From the elements of a parsed `JsonDocument` | 888 µs, 902 KB | 589 µs, 418 KB |
| 1,000 objects of 20 members, from bytes | 1,060 µs, 376 KB | 915 µs, 376 KB |

Writing is ahead of the serializer and level with its source generator.
Reading text or bytes is ahead of it as well, at about three quarters of its time for
these orders and 0.86 for wide objects, and a stream is read in 0.94 of the
time of `DeserializeAsyncEnumerable`: the library reads straight from a
`Utf8JsonReader`, member by member into locals, and makes no `JsonDocument`.
The elements of a parsed document are read from the document, with
hand-written code over the same elements taking 445 µs where the library takes
589 µs; where the elements are there already, the library is the faster of the
two.

[Back to the README](../README.md)
