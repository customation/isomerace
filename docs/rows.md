# What a row can become

- **An object.** Built through its parameterless constructor, or the
  constructor whose parameters the columns can fill (records). Then public
  properties (setter of any visibility) and public fields are set.
- **A struct, record struct or tuple.** Tuples take columns by position.
- **A single value**: number, string, date, `Guid`, enum, `Uri`, `Version`,
  `IPAddress`, `Rune`, `BigInteger`, nullable of those, array. First column. Where
  a `Version`, an `IPAddress`, a `Uri` or a `Rune` has a constructor whose parameters
  have the names of columns, that is used if it takes another column than the first, or if
  the type of the first cannot be read as it: a `Version` from
  the numbers in `major` and `minor` (and `build` and `revision`), an `IPAddress`
  from the four or 16 bytes in `address`. As a member such a type is one value: it
  takes a column of its own, and is not built from prefixed ones. In the .NET Standard build
  `DateOnly` and `TimeOnly`, where the runtime has them, are built from columns so too.
- **`Dictionary<string, object?>` or `dynamic`**: every column by name.

A member takes the column named by `[SourceName("name")]` (several allowed,
first match wins) or `[Column("name")]`, else the column with its own name.
Case and underscores do not matter: `user_id` fills `UserId`. Of columns that differ
in case alone (`City`, `city`) a member takes the one written as it is. `[NotMapped]`
members are skipped. A member without a column, or whose column is null, is
left alone. A constructor parameter without a column gets the default value it
declares (`int Sides = 3`); one that declares none needs its column, or the
constructor is not used. A parameter whose column is null gets the default it
declares, else the type's default.

A member that is an object, a class or a struct, and has no column of its own is
built from the columns named with its name in front, so a join needs no splitting:

```csharp
// Order.Customer.Name and Order.Customer.Address.City
connection.Query<Order>("select o.*, c.name as customer_name, c.city as customer_address_city from ...");
```

The nested object is only created when one of its columns has a value: after
a left join without a match, `Customer` stays null. A column fills one member;
`CustomerId` goes to `Order.CustomerId` if there is one, else to `Customer.Id`.

- A struct works as a class does. `Address?` is null when every column of it is
  null; `Address` keeps what it is then. What the columns do not have, a struct keeps:
  the values the class it is in gave it, or those of the object that is filled.
- An object without a parameterless constructor (a record, a readonly struct) is
  built through its constructor, objects among its parameters included. One whose
  constructor takes a member the row has no column for is given the default for it
  (in an object that is filled, what its holder has), where the row has a value for another.
- An object that cannot be built from the columns that are there is left alone: a
  class is null, a struct keeps what it is. So is one whose constructor refuses its
  values while one of them has no column, is null or is an empty text; an error of a
  constructor that is given all of its values is let through. A struct, and an object
  that only a constructor makes, is left alone too where there is no conversion from a column
  to its member. A value that has a conversion and cannot be read by it is an error.
- Objects go four deep; a deeper one is left alone. A column of what the object
  computes (`PeriodLength` of a start and an end) is passed over.
- `Mapper<T>.Map(dictionary)` builds them from keys by the same rules.

Array columns fill arrays, lists and sets, converting the elements if need be.

Values are converted when column and member types differ: between numbers
(checked; a `BigInteger` is made from text alone), strings to anything parsable (invariant culture), numbers and names
to enums, and a few date and `Guid` forms. Strings become a `Uri` (absolute or
relative, the text kept), a `Version`, an `IPAddress`, a `Rune` (one character),
a `BigInteger` and any type that is `IParsable<T>` (in the .NET Standard build,
an `IntPtr`, a `UIntPtr` and one with a public static `Parse(string, IFormatProvider)`). A class of your own
derived from `Uri` or `IPAddress` is made from text by its own `Parse`, else by its
public constructor that takes the text first and needs nothing else; for one with neither,
the error says to register a conversion. A class derived from `Uri` that has a public
parameterless constructor is an object as well, built from columns as any other, unless
the row has one column for the whole of it and the class has a constructor that takes the text. Empty text is a value: into a number, a
`Guid`, a `Version` or any other type but `string`, `object` and `Uri` it is an error, also
where the member can be null. Only a CSV field with nothing in it is null. A date or time written to text is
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
