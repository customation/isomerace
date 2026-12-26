# Objects to objects

```csharp
OrderDto dto = Mapper<OrderDto>.Map(order);
Mapper<OrderDto>.Map(order, existingDto);                 // onto an existing object
List<OrderDto> dtos = Mapper<OrderDto>.MapAll(orders);
OrderDto fromObject = Mapper<OrderDto>.Map(someObject);   // declared as object: mapped as the class it is
Mapper<OrderDto>.Project(query);                          // inside a query: see below

Mapper<Order, OrderDto>.Configure(map => map
    .Ignore(dto => dto.Secret)
    .Set(dto => dto.Summary, order => $"{order.Lines.Count} lines"));
```

Members match by name (case and underscores ignored). `CustomerName` is filled
from `Customer.Name`, and the other way round a `Customer` is built from
`CustomerName`, `CustomerId` and so on, so a pair maps both ways without
configuration. Collections map element by element into arrays, lists, sets and
dictionaries; nested objects map through their own pair; numbers, enums and
strings convert. A value of the same type is copied as it is, so a nested
object of the same class is shared, and so is a list (see
[a copy with collections of its own](#a-copy-with-collections-of-its-own)). Null gives the target type's default: a
member of the source object that holds null passes null on, also to a
constructor parameter that declares a default (only a member the source object
does not have gets the declared default). A struct, and an object that only a constructor
makes, is put together from `CustomerName` and so on when one of them has a value: with
none, a nullable struct or a class is null, and a struct keeps what it is. A struct also keeps the members
that the source object does not have. One put together so is left alone where a member has no conversion from
its value, or where its constructor refuses a value that is null or an empty text. Any other member pair with no
conversion is an error when the mapper is compiled, not when it runs.

```csharp
// Each object to the class that matches its own: a Circle among Shapes becomes a CircleDto.
Mapper<Shape, ShapeDto>.Configure(map => map
    .Derived<Circle, CircleDto>()
    .Derived<Square, SquareDto>());

// One target per source object, so a graph with cycles ends (child.Parent.Children...).
Mapper<Parent, ParentDto>.Configure(map => map.PreserveReferences());

// Which target members get nothing? For a test or a check at start-up.
IReadOnlyList<string> unfilled = Mapper<Order, OrderDto>.UnmappedMembers;
Mapper<Order, OrderDto>.AssertMapped();
```

## From an interface

```csharp
public interface IEntity { string Id { get; } }
public interface INamed : IEntity { string Name { get; } }
public interface IBlueprint : INamed { int Version { get; } }

BlueprintModel model = Mapper<BlueprintModel>.Map<IBlueprint>(blueprint);   // Id, Name and Version
```

A source declared as an interface has the public readable properties of that
interface and of every interface it inherits, directly or not, so `Id` and
`Name` are mapped above as well as `Version`. This holds wherever the members
of a source are used: flattened names (`CustomerName` from a `Customer` typed as
an interface), nested members, elements, `Map` onto an existing object,
`MapAll`, `Projection`, the columns of a bulk insert, and writing an object
through a [target](targets.md). The
object behind the interface may be a class, a struct or an explicit
implementation. A name declared more than once is the one nearest to the
source type: the interface's own, then those of the interfaces it lists, then
theirs. Where two unrelated interfaces at the same distance declare a name, the
one whose full type name comes first in ordinal order is used, whatever order
the interfaces are listed in. A class is read by its own and inherited
members, as the runtime reports them.

## From a dictionary

A dictionary with string keys is a source like an object is: each member takes
the value under its name, converted by what it turns out to be.

```csharp
Person person = Mapper<Person>.Map(values);
Item item = Mapper<Item>.Map((object)dynamicRow);   // a row read as dynamic, given a type later
```

A key that is missing, or holds null, leaves the member as the constructor
made it. A constructor parameter without a key gets the default value it
declares; one that declares none gets the type's default where the key is
missing in a dictionary, and the constructor is not used for an object that
has no such member. A dictionary found as a value becomes the object the member asks
for. Whether keys match in any case is up to the dictionary's comparer. A
member typed `object` is likewise converted by what it holds.

A member that is an object, a class or a struct, and has no key of its own by that
comparer is built from the keys with its name in front, by the rules for
[a row](rows.md): in any case, with underscores or without, four deep, and left
alone when none of the keys has a value, or when a value has no conversion to its member. A
dictionary of a class of your own that cannot list its keys gives values by their own keys alone.
Finding these keys costs time for each key of the dictionary: they are looked through when the dictionary has a key that no
member takes while a member or constructor parameter that is an object has no key of its own, and always with `PreserveReferences`.
On the machine of the [measurements](measurements.md) that adds about 5 ns to the 22 ns of a dictionary with three keys, and about 20 ns
with 19 keys; with the netstandard2.0 build on .NET 8 it adds 15 to 20 ns to 29 ns, and 60 to 75 ns. An object of two such keys takes
about 45 ns to build, or 95 ns. Telling whether the keys must be looked through takes up to 3 ns.
A `Version`, an `IPAddress` or a number type is made of a dictionary as it is of a row.

```csharp
Mapper<Order>.Map(new Dictionary<string, object?> { ["Id"] = 1, ["CustomerName"] = "Ada", ["Customer_Address_City"] = "Bergen" });
```

## A value for the call

A function set with `Set`, or a conversion added with `Mapper.AddConversion`,
gets the source object only. When it needs more, something that differs from
call to call (lookups, a tenant, a clock), it asks for it as a second
parameter, and the call is made with `With`:

```csharp
public sealed record Lookups(IReadOnlyDictionary<string, string> Titles, IReadOnlyDictionary<string, int> Ranks);

Mapper<Step, StepModel>.Configure(map => map
    .Set(model => model.Title, (Step step, Lookups lookups) => lookups.Titles[step.Id]));

Mapper.AddConversion<Activity, Lookups, ActivityModel>(
    (activity, lookups) => new ActivityModel(activity.Id, lookups.Ranks[activity.Id]));

BlueprintModel model = Mapper<BlueprintModel>.With(lookups).Map(blueprint);   // Steps and Activities get the same lookups
```

`With` gives a small value with `Map(source)`, `Map(source, target)` and
`MapAll(sources)`, which do what the methods of the same name on `Mapper<TTarget>` do.
The value is in force until the method returns, on the calling thread, for
every pair, conversion and function it reaches: nested members, collection
elements and dictionary values too. A mapping call made inside it without a
value of its own keeps it; one made `With` its own replaces it until that call
returns, also when it throws. Nothing is lazy: no method of `With` gives a
result that is read after the call has returned, so a method that does (such as
`Mapper<T>.For`, or `Stream`) takes no value.

A function that asks for a `TContext` gets the value of the call when it is one:
the class itself, a class derived from it, or an interface it implements. A
call with no value, or with one that is not a `TContext`, is an
`InvalidOperationException` when the function is called (not when the pair is
compiled), which names the pair and member or the conversion, the type it needs
and, if there is one, the type it got. A null value is no value. A pair or
conversion that asks for none costs nothing for this: nothing more is compiled
into it and nothing more is done per call. A struct given as the value is boxed
once per call. `Configure` replaces what a pair was set with, functions that take a
value included. A registered conversion is one per pair of types: a conversion
with a value replaces one without, and the other way round.

A value is given to mapping calls only. Reading and writing that is not made with
`With` (a write through `Mapper.Write`, bulk insert, a query through
`Projection`) has none to give: a conversion that asks for one is an
`InvalidOperationException` there, as it is for any call made without `With`.

## A copy with collections of its own

A member whose source value has the member's type is passed on as it is, so
`Mapper<Draft>.Map(draft)` gives a new `Draft` that shares every list
with the original: a copy one level deep. Two switches on the pair change that
for collections:

```csharp
Mapper<Draft, Draft>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());

Draft copy = Mapper<Draft>.Map(draft);
// copy.Steps is a new List<Step> with the same Step objects; copy.Tags, null on the original, is an empty list
```

`CopyCollections()` gives a collection member whose value would be passed on as
it is a collection of its own, with the same elements. The kind is the one the
engine builds for the member's type: a list for `List<T>` and for `IList<T>`,
`ICollection<T>`, `IEnumerable<T>`, `IReadOnlyList<T>` and
`IReadOnlyCollection<T>`; an array; a `HashSet<T>` for `HashSet<T>`, `ISet<T>`
and `IReadOnlySet<T>`; a `Dictionary<TKey, TValue>` for it and for
`IDictionary<,>` and `IReadOnlyDictionary<,>`. A set and a dictionary keep the
comparer of the original where that is a `HashSet<T>` or a `Dictionary<,>`.
The elements are passed on as they are: an element that is an object is the
same object, and an element that is a collection is not copied.

A `string`, a `byte[]` and a `Memory<T>` (a view of memory, not a sequence of
items) are single values, not collections, and are passed
on. A member of a collection type that the engine cannot build (a class of your
own that derives from `List<T>`, an immutable collection) is an
`InvalidOperationException` when the pair is compiled, which names the member
and says that it can be given a value with `Set` or left alone with `Ignore`.
A member set with `Set` is the value you gave and is left as it is.

`EmptyCollectionsForNull()` gives a collection member whose source value is
null an empty collection of the member's kind. That holds where the member and
the source differ in type too, which otherwise passes a null on as null, and
for a member of a type the engine cannot build, which is an error as above. A
collection that is there is mapped as it is without this: without `CopyCollections()` a
list of the member's type is still shared. A value that is missing, not null (a
path through a null object, a key a dictionary lacks), is not made empty.

Both hold for the pair they are set on, for a created and for a filled target
(`Map(source, target)`, where a null gives the member an empty collection in
place of what it held, as it does for a created one) and for constructor
parameters that are collections. They do not reach into other pairs: a nested
object mapped through its own pair follows that pair's configuration, and a
nested object of the same class is still passed on as it is. A pair that sets
neither pays nothing for them. In a query (`Projection`) both
are ignored: nothing is copied there.

The objects in the collections are still the original's. A copy of every object
that can be reached, with no constructor or setter needed, is
[`Mapper<T>.DeepCopy`](copying.md).

## Inside a query

```csharp
List<OrderDto> dtos = Mapper<OrderDto>.Project(db.Orders.Where(order => order.Open)).ToList();
Expression<Func<Order, OrderDto>> projection = Mapper<Order, OrderDto>.Projection;

Mapper<Order, OrderDto>.Configure(map => map
    .SetExpression(dto => dto.Total, order => order.Lines.Sum(line => line.Quantity * line.Price)));
```

`Projection` is the mapping as an expression tree, picked by the same rules.
A provider that translates queries (tested with an object-relational mapper on
SQLite) turns it into SQL: joins for the flattened and nested members, and only
the columns the target needs. `Mapper<T>.Project` uses it for such providers and the
compiled mapper for queries over objects in memory. A member set with `Set`
takes a function, which no provider can translate (one that takes a
[value for the call](#a-value-for-the-call) too), so a projection with one is
an error; `SetExpression` works in both. Derived pairs and preserved references
do not apply inside a query, and a pair that [folds](folding.md) (the target
collects `Lines` from `LinesId` on a flat source) cannot be projected.

[Back to the README](../README.md)
