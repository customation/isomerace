# Objects to objects

```csharp
OrderDto dto = Mapper<OrderDto>.Map(order);
Mapper<OrderDto>.Map(order, existingDto);                 // onto an existing object
List<OrderDto> dtos = Mapper<OrderDto>.MapAll(orders);
OrderDto fromObject = Mapper<OrderDto>.Map(someObject);   // declared as object: mapped as the class it is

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
object of the same class is shared. Null gives the target type's default: a
member of the source object that holds null passes null on, also to a
constructor parameter that declares a default (only a member the source object
does not have gets the declared default). A member pair with no conversion is an error when the mapper is compiled, not
when it runs.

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

## Inside a query

```csharp
List<OrderDto> dtos = db.Orders.Where(order => order.Open).MapTo<OrderDto>().ToList();
Expression<Func<Order, OrderDto>> projection = Mapper<Order, OrderDto>.Projection;

Mapper<Order, OrderDto>.Configure(map => map
    .SetExpression(dto => dto.Total, order => order.Lines.Sum(line => line.Quantity * line.Price)));
```

`Projection` is the mapping as an expression tree, picked by the same rules.
A provider that translates queries (tested with Entity Framework Core on
SQLite) turns it into SQL: joins for the flattened and nested members, and only
the columns the target needs. `MapTo` uses it for such providers and the
compiled mapper for queries over objects in memory. A member set with `Set`
takes a function, which no provider can translate, so a projection with one is
an error; `SetExpression` works in both. Derived pairs and preserved references
do not apply inside a query, and a pair that [folds](folding.md) (the target
collects `Lines` from `LinesId` on a flat source) cannot be projected.

[Back to the README](../README.md)
