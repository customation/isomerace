# Mapper<T>: mapping what you have

`Mapper<T>` makes a `T` from anything you already hold: an object, a
dictionary, a `DataRow`, a `DataTable`, a reader.

```csharp
using IsomerAce.Data;   // for MapAllAsync

OrderDto dto = Mapper<OrderDto>.Map(order);
Person person = Mapper<Person>.Map(values);                       // a Dictionary<string, object?>
Customer customer = Mapper<Customer>.Map(dataRow);
Mapper<Customer>.Map(dataRow, existing);                          // onto an existing object
List<Customer> fromTable = Mapper<Customer>.MapAll(table);
List<Customer> customers = Mapper<Customer>.MapAll(reader);       // the remaining rows
List<Customer> awaited = await Mapper<Customer>.MapAllAsync(reader);
Func<DbDataReader, Customer> read = Mapper<Customer>.For(reader); // looked up once, for a loop
```

The source type is taken from the argument as declared, so
`Mapper<OrderDto>.Map(order)` is `Mapper<Order, OrderDto>.Map(order)`. A source
declared as `object` is mapped as the type it has at run time, and null gives
the target's default. `Mapper<TSource, TTarget>` is the form that names both
types; it holds `Configure`, `Projection`, `UnmappedMembers` and
`AssertMapped`. A pair's configuration holds for `Mapper<TTarget>` when the
source is declared as that pair's source type. Rows, tables and readers have
nothing to configure: their columns decide.

`Map` takes one item and `MapAll` many: a `DataTable`, its `Rows`, a list, any
sequence, or a reader. A reader or `IDataRecord` is mapped from the row it is
on, with its columns checked on each call. `Map` of a table or a list, or
`MapAll` of a single object, throws `InvalidOperationException`. A
`DataRow` is mapped by the columns of its table.

Given an existing object as a second argument, `Map` sets its members and
returns it. From a row or a reader, a member whose column is null or absent
keeps its value, and a nested object the target already holds is filled in
place. A class mapped to itself gives a copy one level deep, through `Map`
and per element through `MapAll`: its lists are shared with the original,
unless the pair says `CopyCollections()` (new collections with the same
elements) or `EmptyCollectionsForNull()` (an empty one for a null)
([objects](objects.md#a-copy-with-collections-of-its-own)).

A source declared as an interface has the members of the interfaces it
inherits too: `Mapper<BlueprintModel>.Map<IBlueprint>(blueprint)` maps `Id` and
`Name` of `IEntity` and `INamed`, as well as what `IBlueprint` declares itself
([objects](objects.md#from-an-interface)).

`Mapper<TTarget>.With(value)` makes the calls that follow with a value for the
functions that need one besides the source (`Set` and `MapperConversions.Add`
with a second parameter), for `Map` and `MapAll`, onto a new object or an
existing one ([objects](objects.md#a-value-for-the-call)). `For` and
`MapAllAsync` give a method or a task that runs later, and take no value.

Any `IDataReader` works. A `DbDataReader` gets a mapper tuned to its class;
a reader that is not one (some CSV and legacy readers) is read through the
interface, with the same results.

[Back to the README](../README.md)
