# What a row can become

- **An object.** Built through its parameterless constructor, or the
  constructor whose parameters the columns can fill (records). Then public
  properties (setter of any visibility) and public fields are set.
- **A struct, record struct or tuple.** Tuples take columns by position.
- **A single value**: number, string, date, `Guid`, enum, nullable of those, array. First column.
- **`Dictionary<string, object?>` or `dynamic`**: every column by name.

A member takes the column named by `[SourceName("name")]` (several allowed,
first match wins) or `[Column("name")]`, else the column with its own name.
Case and underscores do not matter: `user_id` fills `UserId`. `[NotMapped]`
members are skipped. A member without a column, or whose column is null, is
left alone. A constructor parameter without a column gets the default value it
declares (`int Sides = 3`); one that declares none needs its column, or the
constructor is not used. A parameter whose column is null gets the default it
declares, else the type's default.

A member that is an object and has no column of its own is built from the
columns named with its name in front, so a join needs no splitting:

```csharp
// Order.Customer.Name and Order.Customer.Address.City
connection.Query<Order>("select o.*, c.name as customer_name, c.city as customer_address_city from ...");
```

The nested object is only created when one of its columns has a value: after
a left join without a match, `Customer` stays null. A column fills one member;
`CustomerId` goes to `Order.CustomerId` if there is one, else to `Customer.Id`.
Array columns fill arrays, lists and sets, converting the elements if need be.

Values are converted when column and member types differ: between numbers
(checked), strings to anything parsable (invariant culture), numbers and names
to enums, and a few date and `Guid` forms. A date or time written to text is
ISO 8601, and text read as a date keeps what it says about the zone: one that
ends in `Z` is UTC, one that says nothing has no kind. Text without an offset
read as a `DateTimeOffset` is taken as UTC. A `DateTimeOffset` becomes a
`DateTime` as the same moment in UTC, a `DateTime` that is not
UTC becomes a `DateTimeOffset` in the machine's zone (one from MySQL
[is taken as UTC](queries.md#provider-notes)), and a `Guid` becomes its 16 bytes. Add
your own at start-up:

```csharp
Mapper.AddConversion<string, Money>(text => Money.Parse(text));
```

A failure says which column and member:
`Column 'Weight' (String) could not be read into Item.Weight (Double): ...`

A join that returns one row per child is folded into parents that hold their
children: see [Folding](folding.md).

[Back to the README](../README.md)
