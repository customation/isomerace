# Mapper<T>: mapping what you have

`Mapper<T>` makes a `T` from anything you already hold: an object, a
dictionary, a `DataRow`, a `DataTable`, a reader.

```csharp
using Customation.IsomerAce.Data;   // for MapAllAsync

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
and per element through `MapAll`.

Any `IDataReader` works. A `DbDataReader` gets a mapper tuned to its class;
a reader that is not one (some CSV and legacy readers) is read through the
interface, with the same results.

[Back to the README](../README.md)
