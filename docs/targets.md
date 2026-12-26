# Writing to targets of your own

The other documents read values into objects and tables. A target goes the
other way: it says how values are written to a writer of yours (a
`Utf8JsonWriter`, a line of a CSV file, a dictionary being built), and the
engine does the rest. It reads the values from any source it knows, converts
them to the types the target can write, and compiles the method that makes the
calls.

A target is a class derived from `Target<TWriter, TName>`. `TWriter` is what is
written to, and should be a class, since a struct would be passed by value to
every call. `TName` is what a name is to the target: the name itself, an
encoded name, a tag. The constructor takes the function that makes it,
optionally a second one for the keys of dictionaries, and optionally how deep
the target writes (see [Names, keys and depth](#names-keys-and-depth)).

```csharp
public abstract class Target<TWriter, TName>
{
    protected Target(Func<string, TName> name, Func<string, TName>? key = null, int maxDepth = 1_000);

    protected void Put<T>(Action<TWriter, TName, T> put);
    protected void Put(Func<Type, Delegate?> put);
    protected void PutNull(Action<TWriter, TName> put, bool members = true);
    protected void PutElement<T>(Action<TWriter, T> put);
    protected void PutElement(Func<Type, Delegate?> put);
    protected void PutNullElement(Action<TWriter> put);
    protected void Item(Action<TWriter> begin, Action<TWriter> end);
    protected void Nested(Action<TWriter, TName> begin, Action<TWriter> end);
    protected void Collection(Action<TWriter, TName> begin, Action<TWriter> end);
    protected void Items(Action<TWriter> begin, Action<TWriter> end);

    protected virtual bool Includes(MemberInfo member);
    protected virtual TName NameOf(MemberInfo member, string name);

    public Output<long> To(TWriter writer);
    public Action<TSource, TWriter> For<TSource>();
    public Action<TSource, TWriter> For<TSource>(TSource sample);
    public bool TryFor<TSource>(out Action<TSource, TWriter>? write);
    public IReadOnlyList<string> Names<TSource>();
    public IReadOnlyList<string> Names<TSource>(TSource sample);
    public IReadOnlyList<string> Unwritten<TSource>();
    public IReadOnlyList<string> Unwritten<TSource>(TSource sample);
}
```

The `protected` methods that register say what the target can write. Call them
in the constructor. The two `virtual` ones say which members are written and
under what name; override them where the target has attributes of its own to
honour (see [Members](#members)). `To(writer)` is the rest: it makes the
output that `Mapper.Write` and `Mapper.WriteAll` write to, over a writer that
stays yours (see [Writing](#writing)); `For` gives the compiled method, for
a loop of your own.

## A JSON target

```csharp
public sealed class JsonTarget : Target<Utf8JsonWriter, JsonEncodedText>
{
    public JsonTarget()
        : base(name => JsonEncodedText.Encode(name))
    {
        Put<int>((writer, name, value) => writer.WriteNumber(name, value));
        Put<long>((writer, name, value) => writer.WriteNumber(name, value));
        Put<double>((writer, name, value) => writer.WriteNumber(name, value));
        Put<decimal>((writer, name, value) => writer.WriteNumber(name, value));
        Put<bool>((writer, name, value) => writer.WriteBoolean(name, value));
        Put<Guid>((writer, name, value) => writer.WriteString(name, value));
        Put<DateTime>((writer, name, value) => writer.WriteString(name, value));
        Put<string>((writer, name, value) => writer.WriteString(name, value));
        PutNull((writer, name) => writer.WriteNull(name));

        PutElement<int>((writer, value) => writer.WriteNumberValue(value));
        PutElement<long>((writer, value) => writer.WriteNumberValue(value));
        PutElement<double>((writer, value) => writer.WriteNumberValue(value));
        PutElement<decimal>((writer, value) => writer.WriteNumberValue(value));
        PutElement<bool>((writer, value) => writer.WriteBooleanValue(value));
        PutElement<Guid>((writer, value) => writer.WriteStringValue(value));
        PutElement<DateTime>((writer, value) => writer.WriteStringValue(value));
        PutElement<string>((writer, value) => writer.WriteStringValue(value));
        PutNullElement(writer => writer.WriteNullValue());

        Item(writer => writer.WriteStartObject(), writer => writer.WriteEndObject());
        Nested((writer, name) => writer.WriteStartObject(name), writer => writer.WriteEndObject());
        Collection((writer, name) => writer.WriteStartArray(name), writer => writer.WriteEndArray());
        Items(writer => writer.WriteStartArray(), writer => writer.WriteEndArray());
    }
}
```

Make one instance and keep it. It holds the methods it compiled, one for each
source type, made on first use.

The library has a JSON target of its own, `JsonTarget`, written the same way on
this public API only: it writes the text `JsonSerializer` writes, and also
writes to streams and from readers without blocking. It is
[documented here](json.md); the one above is the short form of the idea.

```csharp
public sealed class Address
{
    public string? City { get; set; }
    public string? Street { get; set; }
}

public sealed class Line
{
    public string? Product { get; set; }
    public int Quantity { get; set; }
}

public sealed class Order
{
    public int Id { get; set; }
    public string? Customer { get; set; }
    public Address? Address { get; set; }
    public decimal Total { get; set; }
    public DateTime? Placed { get; set; }
    public List<Line> Lines { get; set; } = [];
}

JsonTarget json = new();

using MemoryStream stream = new();

using (Utf8JsonWriter writer = new(stream))
{
    Mapper.Write(order, json.To(writer));
}

string text = Encoding.UTF8.GetString(stream.ToArray());
```

With an order that has an id 7, the customer Ada, an address, a total of 25.5
and two lines, `text` is:

```
{"Id":7,"Customer":"Ada","Address":{"City":"London","Street":"Main St"},"Total":25.5,"Placed":null,"Lines":[{"Product":"Anvil","Quantity":2},{"Product":"Rope","Quantity":1}]}
```

`Mapper.Write` takes the item first and the output second, as `Mapper<T>.Map`
takes what it reads first. `json.To(writer)` is the output: this target, writing
to this writer, and it gives back how many items were written. The same target
writes a list of orders: `Mapper.WriteAll(orders, json.To(writer))` gives an
array of such objects.

## Writing

`Mapper` writes, and a target says how. Each call is an item or items, and an
output:

| | |
|---|---|
| `Mapper.Write(item, output)` | One item: an object, a dictionary, a single value, a sequence as a collection, a row, a source's item. |
| `Mapper.WriteAll(items, output)` | Every item of a list, a table, a reader or a sequence, as a collection without a name. |
| `Mapper.WriteAllAsync(items, output, cancellationToken)` | The same, reading a `DbDataReader` and an `IAsyncEnumerable<T>` without blocking, and sending on between items. |

`target.To(writer)` gives the output for a writer that you own: it is left as
it is, and the call gives back the number of items written. The library's JSON
outputs (`Json.ToText()`, `Json.To(stream)`) make the writer themselves and
give back the text or the count; see [JSON](json.md#writing). Your own output is
[below](#an-output-of-your-own).

## Two contexts

A value is written **named** where it is a value of an object: a member, a
column, a key. It is written as an **element** where it has no name: the item
given to `Mapper.Write`, an element of a collection. Each registration is for one of
the two.

There are three kinds of thing: a **single value**, an **object** (named
values) and a **collection** (elements). `Mapper.Write(5, json.To(writer))` writes
a single value as an element. `Mapper.Write(order, json.To(writer))` writes an
object as an element. `Mapper.Write(new List<string?> { "a", null }, json.To(writer))`
writes a collection as an element, which with the JSON target above is `["a",null]`.

## What a target registers

**`Put<T>(put)`** is how a named value of exactly `T` is written. The put gets
the writer, the name as `TName`, and the value. Each is called with the value
of the type it is registered for, so there is no boxing.

```csharp
Put<int>((writer, name, value) => writer.WriteNumber(name, value));
```

**`PutNull(put)`** is how a named value that is missing or null is written. A
`null` string, a nullable without a value, a null object or collection, a
column that is `DBNull`, a value the source says it does not have. Without
`PutNull` such a value is left out.

```csharp
PutNull((writer, name) => writer.WriteNull(name));
```

`PutNull(put, members: false)` leaves a member that holds null out, as if there
were no `PutNull`, and uses the put only for an entry of a dictionary whose
value is null: a member, a member written in the place of its object (see
[Objects in objects](#objects-in-objects)) and a column of a row, a table or a
reader are left out where they hold null, a dictionary's entry is not. A format
where an absent member and a null entry mean different things wants this. The
default is `members: true`, which writes every null that has a name. A later
`PutNull` replaces an earlier one, `members` included.

**`PutElement<T>(put)`** and **`PutNullElement(put)`** are the same for an
element: an item that is one value, an element of a collection. Without
`PutNullElement` a null element is left out.

```csharp
PutElement<int>((writer, value) => writer.WriteNumberValue(value));
PutNullElement(writer => writer.WriteNullValue());
```

**`Item(begin, end)`** begins and ends an object without a name: each item
given to `Mapper.Write`, each element that is an object. Without it nothing is written
around the values of an item. A CSV line target ends the line here.

```csharp
Item(writer => writer.WriteStartObject(), writer => writer.WriteEndObject());
```

**`Nested(begin, end)`** begins and ends an object under a name. `begin` gets
the writer and the name. Without it an object that is a member of an object is
written in the place of its member (see [Objects in objects](#objects-in-objects)).

```csharp
Nested((writer, name) => writer.WriteStartObject(name), writer => writer.WriteEndObject());
```

**`Collection(begin, end)`** begins and ends a collection under a name. Without
it a collection under a name is left out.

```csharp
Collection((writer, name) => writer.WriteStartArray(name), writer => writer.WriteEndArray());
```

**`Items(begin, end)`** begins and ends a collection without a name: what
`Mapper.WriteAll` writes, a list given to `Mapper.Write`, a list in a list. Without it
nothing is written around the elements.

```csharp
Items(writer => writer.WriteStartArray(), writer => writer.WriteEndArray());
```

**`Put(type => ...)`** and **`PutElement(type => ...)`** are open: they are
asked for a type and give its put. See [Open puts](#open-puts).

Each registration for the same thing replaces the earlier one and keeps its
place in the order. A null delegate is an `ArgumentNullException`. A
registration after the target has compiled a method is an
`InvalidOperationException` ("register in the constructor"), since the compiled
method would not see it.

A put is a delegate like any other. A lambda, a `static` method, a method of an
object and a multicast delegate all work; see [What it costs](#what-it-costs).

## How a value is written

The method for a type is compiled for what the type says it holds: the members
of a class, the columns of a table. Each value is written by the first of these
rules that applies. "A put for `T`" means `Put<T>` for a named value and
`PutElement<T>` for an element. A nullable wrapper is removed first: an `int?`
is an `int` that may be missing.

1. **A put for exactly the value's type.**
2. **A put an open `Put` or `PutElement` gives for the type** (see
   [Open puts](#open-puts)). It takes the place of what the engine would do with
   the type, also for a class or a collection.
3. **A conversion registered with `Mapper.AddConversion`** from the value's
   type to a type the target has a put for: the value is converted, then put.
   Where several puts qualify, the first registered is the one.
4. **The value is declared as `object`.** It is written as the class it
   turns out to have, by these rules for that class. `DBNull` is null. The
   method for each class met is made once and kept in the target. A target
   that has a put for `object` does not get this: rule 1 gives it the value as
   it is.
5. **A dictionary with string keys** is an object whose values are its
   entries. Each key is a name, made by the key function (the name function
   where there is none) once for each distinct key, up to 1,024 keys for each
   table of keys the target keeps (one for the types it writes, one for each
   source of your own that is not registered, one for each shape of rows or
   reader); a key that comes after that is named again for each write. Each
   value is written by these rules for the dictionary's value type. A dictionary
   with other keys is a sequence of `KeyValuePair<TKey, TValue>` (rule 6), each an
   object of a `Key` and a `Value`; the JSON target alone writes keys that have a
   text [as names](json.md#dictionaries).
6. **A sequence** is a collection: an array (also `byte[]`), a list, a set,
   anything that is an `IEnumerable<T>` but not a `string`. Each element is
   written by these rules, as an element. A sequence that does not say what it
   holds (an `ArrayList`) has objects for elements, each written as the class
   it is.
7. **A single value** is written by the first put, in the order the puts were
   registered, for a type that takes it without loss:
   - its own type, or one it is assignable to;
   - for an enum, its number type, or a number type that holds it;
   - for a number, a wider number that holds every value of it: a `short` goes
     to `int`, `long`, `float`, `double` or `decimal`; an `int` to `long`,
     `double` or `decimal`; a `float` to `double`. Never narrower, and never a
     `float` to an `int`;
   - for text: where the engine has a conversion to text, a `string` put takes
     an enum by its name, a `char`, and any other value type in the invariant
     culture (`True`, a date, a `Guid`).

   Failing that, a put for `object` gets the value boxed. Failing that, the
   method cannot be made.
8. **A value that is one value although it has properties** is written by the
   first put that takes it without loss, or is for `string`, which is given its
   text; failing that, by the put for `object`. That is a `Uri` (its text is
   the one it was made from), a `Version`, an `IPAddress`, a `Rune`, a class
   derived from one of them (but a class derived from `Uri` with a public parameterless
   constructor is an object), a `BigInteger`, `Half`, `Int128` or `UInt128`, and
   what is no object of members to write: a `Type`, a `CultureInfo`, a
   `MemberInfo`, an `Assembly`, a delegate. A target with none of these puts
   goes on to rule 9.
9. **Anything else is an object** with values of its own: a class or struct
   with readable properties and public fields, a record, or an item of a
   registered source. Its values are written by a method of the target's own for
   that type.

The order of registration is the target's say. With numbers registered before
text, an enum is a number. With `Put<string>` first, it is its name:

```csharp
public sealed class NumbersFirst : Target<StringBuilder, string>
{
    public NumbersFirst()
        : base(name => name)
    {
        Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
        Put<string>((writer, name, value) => writer.Append(name).Append("='").Append(value).Append("';"));
    }
}

public sealed class TextFirst : Target<StringBuilder, string>
{
    public TextFirst()
        : base(name => name)
    {
        Put<string>((writer, name, value) => writer.Append(name).Append("='").Append(value).Append("';"));
        Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
    }
}

public enum Status { Open = 1, Closed = 2 }

public sealed class Ticket
{
    public Status Status { get; set; }
}

StringBuilder numbers = new();
StringBuilder text = new();

Mapper.Write(new Ticket { Status = Status.Closed }, new NumbersFirst().To(numbers));   // Status=2;
Mapper.Write(new Ticket { Status = Status.Closed }, new TextFirst().To(text));          // Status='Closed';
```

Register `Put<string>` last unless numbers should be text.

A conversion of your own is registered for the whole process, as for mapping,
and a target uses it by rule 3:

```csharp
public readonly record struct Celsius(double Degrees);

public sealed class Reading
{
    public Celsius Outside { get; set; }
}

Mapper.AddConversion<Celsius, double>(static celsius => celsius.Degrees);

Mapper.Write(new Reading { Outside = new Celsius(21.5) }, json.To(writer));   // {"Outside":21.5}
```

A value that no rule takes is an `InvalidOperationException` when the method is
made, not when the value is written. A target with only `Put<int>` and a class
with a `bool`:

```
Flagged.Active cannot be written by IntsOnly: it has no Put for Boolean, and none that takes one without loss.
```

For an element it says `PutElement`. The text names the value (a member as
`Class.Member`, a column as `Column 'Name' (String)`).

A target that has a `string` put never meets this for a value type: rule 7
writes it as text. The CSV target below writes a `bool` as `True`.

Types are the static types the source declares, except for `object`. A member
declared as a base class is written as that class, not as the derived class it
holds. A member declared as `object` is written as the class it holds, unless
the target has a put for `object` (see the dictionary target below).

## Open puts

A target that can write a whole family of types (every enum, every type of a
library) does not list them. `Put(type => ...)` and `PutElement(type => ...)`
are asked for a type that has no put of its own, and give the put for it, or
null:

```csharp
Put(type => type.IsEnum ? EnumPut(type) : null);

private static Delegate EnumPut(Type type)
    => (Delegate)typeof(JsonTarget).GetMethod(nameof(MakeEnumPut), BindingFlags.NonPublic | BindingFlags.Static)!
        .MakeGenericMethod(type).Invoke(null, null)!;

private static Action<Utf8JsonWriter, JsonEncodedText, T> MakeEnumPut<T>() where T : struct, Enum
    => (writer, name, value) => writer.WriteString(name, value.ToString());
```

- `Put` gives an `Action<TWriter, TName, T>` for the type `T` it is asked for;
  `PutElement` gives an `Action<TWriter, T>`. Nothing else will do: a delegate
  of any other type is an `InvalidOperationException` that names the target,
  the type and what was given.
- A value of type `T` that has no exact `Put<T>` (or `PutElement<T>`) is
  looked up by asking each open put for `T`, in the order they were
  registered. The first delegate given is used as the exact put for `T` would
  be. Null from all of them leaves the type to the rules that follow (rule 2).
- Each type is asked once for each open put in a target. The answer, null
  included, is kept.
- The type asked for is never a `Nullable<T>`: a nullable is its underlying
  type, and a missing value is `PutNull`.
- An answer takes the place of what the engine would otherwise do with the type,
  also for a class or a collection: a target that answers for one writes it
  itself, and nothing of it is read member by member.
- Open puts are added, not replaced: a second `Put(type => ...)` is asked after
  the first. They are registered in the constructor like every put.

## Members

An object is written member by member: its public readable properties and
public fields. Two `virtual` methods say which and under what name:

```csharp
protected virtual bool Includes(MemberInfo member) => true;
protected virtual TName NameOf(MemberInfo member, string name) => /* the name function */;
```

A target with attributes of its own to honour overrides them:

```csharp
public sealed class IgnoringTarget : Target<StringBuilder, string>
{
    // ... puts as above ...

    protected override bool Includes(MemberInfo member)
        => member.GetCustomAttribute<IgnoreAttribute>() == null;

    protected override string NameOf(MemberInfo member, string name)
        => member.GetCustomAttribute<RenameAttribute>()?.Name ?? base.NameOf(member, name);
}
```

- Both are asked once for each member when a method is compiled, never for each
  item, and a target that overrides neither costs nothing.
- A member that is not included is not written. It is not listed by
  `Unwritten` (it is left out on purpose, not for want of a way to write it)
  and not by `Names`. `Names` lists the names as the engine has them, before
  `NameOf`.
- `name` is what the engine would call the member: its own name, or, for a
  member written in the place of its object, the flattened name
  (`AddressCity`). `base.NameOf(member, name)` gives it to the name function.
- An object written in the place of its member (no `Nested`) is left out whole
  when `Includes` says no for the member that holds it. The members inside it
  are asked one by one, each with its flattened name.
- Not members, and not asked: the columns of a row, a table or a reader, the
  keys of a dictionary, the names a [source of your own](sources.md) lists.
  Those are named by the name function (and the key function).

## Names, keys and depth

The constructor takes two functions and a number. **`name`** names what the
engine derives from code and schema: the members of an object, a member
written in the place of its object (its flattened name), the columns of rows
and readers, the names of a source of your own. **`key`** names the keys of a
dictionary written as an object, which are data. Without `key`, keys are named
by `name`. A format that has a naming policy for members (camel case) gives
`key` too, or the policy renames data:

```csharp
public sealed class CamelCaseTarget : Target<Utf8JsonWriter, JsonEncodedText>
{
    public CamelCaseTarget()
        : base(name => JsonEncodedText.Encode(char.ToLowerInvariant(name[0]) + name[1..]),
               key => JsonEncodedText.Encode(key))
    {
        // ...
    }
}
```

`Counts["Mon"]` is `"Mon"` there, and the member `Counts` is `counts`.

**`maxDepth`** is how many objects, collections and dictionaries may be inside
one another in an item that is written, the item included. It is 1,000 unless
the target gives another number, and a number below 1 is refused with an
`ArgumentOutOfRangeException`. An item that goes deeper fails, as a graph that
contains itself does (see [Limits](#limits)). A target whose trees are deeper
takes a higher number, and passes the choice on to its callers where they
should have it:

```csharp
public sealed class XmlTarget : Target<XmlWriter, string>
{
    public XmlTarget(int maxDepth = 1_000)
        : base(name => name, maxDepth: maxDepth)
    {
        // ...
    }
}
```

The number belongs to the target: it is a constant of every method the target
compiles, also those for rows and for a source of your own written through it,
so it costs nothing when an item is written, and two targets with different
numbers share no method. A level needs stack, and a high number does not give
a thread more of it: where the stack would run out first, the write fails with
the same message.

## A CSV target

To write a CSV file, hand `Csv.ToText()`, `Csv.ToUtf8()`, `Csv.To(stream)` or
`Csv.ToFile(path)` to `Mapper`: see [writing a CSV file](csv.md#writing-a-csv-file).
This one shows how a target of your own is made.

A line of a CSV file is a writer of its own: the fields are collected, and
`Item`'s end writes them out. There is no `Nested` and no `Collection`.

```csharp
public sealed class CsvLine
{
    public List<string> Fields { get; } = [];

    public StringBuilder Text { get; } = new();
}

public sealed class CsvTarget : Target<CsvLine, string>
{
    public CsvTarget()
        : base(name => name)
    {
        Put<int>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<long>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<double>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<decimal>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
        Put<DateTime>((line, _, value) => line.Fields.Add(value.ToString("s", CultureInfo.InvariantCulture)));
        Put<string>((line, _, value) => line.Fields.Add(Quoted(value)));
        PutNull((line, _) => line.Fields.Add(string.Empty));
        Item(_ => { }, End);
    }

    private static string Quoted(string value)
        => value.IndexOfAny([',', '"', '\n']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";

    private static void End(CsvLine line)
    {
        line.Text.Append(string.Join(",", line.Fields)).Append('\n');
        line.Fields.Clear();
    }
}

CsvTarget csv = new();
CsvLine line = new();

Mapper.Write(order, csv.To(line));
Mapper.Write(new Order { Id = 8, Customer = "Smith, J" }, csv.To(line));
```

`line.Text` is:

```
7,Ada,London,Main St,25.5,
8,"Smith, J",,,0,
```

The null `Placed` is an empty field, because `PutNull` writes one: the columns
of a line stay where they are. The address is not nested, since the target has
no `Nested`: its values are written in its place. The lines of the order are
left out, since the target has no `Collection`.

## Objects in objects

Where a value is an object and the target has `Nested`, the object is written
between `Nested`'s begin and end, under its name. Without `Nested`, an object
that is a member of an object is written **flat** in its place. Each of its
values is named with the member's name in front of its own: `Address.City` is
`AddressCity`, and it goes through the name function as one name.

- A struct that may be missing (an `Address?` that is a struct) is flattened
  like the struct. When it has no value, each of its values is missing.
- Flattening goes at most four objects deep. A fifth is left out.
- A target can be given one name twice: a flattened name can be one that another
  member has too (`Address.City` beside a member `AddressCity`). The puts are
  called for both, in the order of the members, so a target that keeps its values
  by name keeps the last. Give one of them another name with `NameOf`, or leave
  one out with `Includes`.
- A flattened object that is null gives each of its values as missing, so
  `PutNull` runs for each one and a CSV line keeps its columns.
- A registered source's item type, a dictionary, and a collection are never
  flattened. Without `Nested` or `Collection` they are left out.
- Flattening is for a member of an object. An object that is an element of a
  collection, a value of a dictionary or a value of a user source is not a
  member, so without `Nested` it is left out. An element that is an object is
  an item: it is written between `Item`'s begin and end.
- Under a name, with `Nested`, there is no limit but the data's own.

A type that contains itself works: a tree of three levels is written by the
target's own method for the type, which is looked up as it is first reached.

## What is left out, and how to see it

A target writes what it can, and says what it could not. **`Names<T>()`** is
the names a written `T` gives, in order, as the source has them (before the
name function and `NameOf`): a header line. Where an object is written in the place of a
member, its names are there. **`Unwritten<T>()`** is what was left out, as
`Class.Member`, or the name alone for a column or a key.

```csharp
csv.Names<Order>();       // Id, Customer, AddressCity, AddressStreet, Total, Placed
csv.Unwritten<Order>();   // Order.Lines
```

`string.Join(",", csv.Names<Order>())` is the header line of the file the CSV
target writes. A single value or a sequence has no names.

The class that is named in `Unwritten` is the object the member belongs to. For
an object flattened into another, it is the inner object's class: a member
`Next` of a `Node` too deep to flatten is `Node.Next`.

## Null and missing values

A value is missing when the source says it has none: a null reference, a
nullable without a value, a null object, collection or dictionary, a column
that is `DBNull`, a value a user source finds blank. A missing named value is
`PutNull(writer, name)`, or nothing where there is no `PutNull`. A missing
element is `PutNullElement(writer)`, or nothing. A scope (`Nested`,
`Collection`, `Item`) is never begun for a null. With `PutNull(put, members:
false)` a member, a member written in the place of its object or a column that
is missing is left out, and the put is for a dictionary entry whose value is
null.

A null item given to `Mapper.Write` is a missing element: `PutNullElement`. A null
`items` given to `Mapper.WriteAll` is an `ArgumentNullException`.

## Dictionaries

A dictionary is an object whose values are its entries, as an item and as a
member. The target below builds dictionaries and lists as it is written to.

```csharp
public sealed class Cursor
{
    private readonly Stack<object> _open = new();

    public object? Result { get; private set; }

    public void Value(string? name, object? value)
    {
        if (_open.Count == 0)
        {
            Result = value;
        }
        else if (_open.Peek() is Dictionary<string, object?> dictionary)
        {
            dictionary[name!] = value;
        }
        else
        {
            ((List<object?>)_open.Peek()).Add(value);
        }
    }

    public void Begin(string? name, object container)
    {
        Value(name, container);
        _open.Push(container);
    }

    public void End() => _open.Pop();
}

public sealed class DictionaryTarget : Target<Cursor, string>
{
    public DictionaryTarget()
        : base(name => name)
    {
        Put<object>((cursor, name, value) => cursor.Value(name, value));
        PutNull((cursor, name) => cursor.Value(name, null));
        PutElement<object>((cursor, value) => cursor.Value(null, value));
        PutNullElement(cursor => cursor.Value(null, null));
        Item(cursor => cursor.Begin(null, new Dictionary<string, object?>()), cursor => cursor.End());
        Nested((cursor, name) => cursor.Begin(name, new Dictionary<string, object?>()), cursor => cursor.End());
        Collection((cursor, name) => cursor.Begin(name, new List<object?>()), cursor => cursor.End());
        Items(cursor => cursor.Begin(null, new List<object?>()), cursor => cursor.End());
    }
}

DictionaryTarget dictionaries = new();
Cursor cursor = new();

Mapper.Write(order, dictionaries.To(cursor));

Dictionary<string, object?> values = (Dictionary<string, object?>)cursor.Result!;
// values["Id"] is 7, values["Address"] is a Dictionary<string, object?>,
// values["Lines"] is a List<object?> of Dictionary<string, object?>, values["Placed"] is null.
```

There is only `Put<object>`, so every single value goes to it, boxed (rule 7).
Because the target has a put for `object`, a member declared as `object` is
given to it as it is, also when it holds an object. With the JSON target a
member declared as `object` holds a `Line`, a number or `DBNull.Value`
and gives `{"Value":{"Product":"Anvil","Quantity":2}}`, `{"Value":5}` and
`{"Value":null}`.

A single item declared as `object` is written as the class it is, also by this
target: `Mapper.Write((object)order, dictionaries.To(cursor))` makes the same
dictionary as `Mapper.Write(order, dictionaries.To(cursor))`.

A `Dictionary<string, int>` member gives an object under the member's name:
`{"Counts":{"a":1,"b":2}}`.

A value that is null is the null put under its key, whatever it is declared as:
a `Dictionary<string, Address?>` with a null value gives `{"a":{...},"b":null}`.
Without `PutNull` the key is left out. A value the target has no way to write (an
object without `Nested`, a list without `Collection`) is left out, and
`Unwritten` says so with the name of the value's type: `Address`.

## Rows, tables, readers and CSV files

The engine does not need a class to know the values. A row, a table, a reader
and a CSV file say what they hold when they are in front of it, so a method is
made for each shape and kept in the target: at most 128 shapes of each kind,
then the cache starts over. A hit compares the columns, allocates nothing and
takes no lock.

A query streamed to JSON, one row at a time, with the JSON target above:

```csharp
using DbDataReader reader = command.ExecuteReader();   // select Id, Name, Price from Item order by Id

Mapper.WriteAll(reader, json.To(writer));
```

```
[{"Id":1,"Name":"Anvil","Price":2.5},{"Id":2,"Name":null,"Price":4},{"Id":3,"Name":"Rope","Price":0.5}]
```

- **`Mapper.Write(reader, output)`** writes the row the reader is on, as one item. It
  does not move the reader.
- **`Mapper.WriteAll(reader, output)`** writes every remaining row between `Items`'s
  begin and end. For a reader with several results, the next result is
  written by the next call, after `NextResult()`; each may have its own shape.
- **A `DataRow`** is one item. **A `DataTable`** and **a `DataRowCollection`**
  are many: `Mapper.WriteAll(table, output)`. A table with no rows is an empty
  collection. **A `DataView`** is the rows it shows, in its order, and **a
  `DataRowView`** is its row, with the values the view shows.
- **A list or array of rows or records**, and any `IEnumerable<T>` of them, is
  many items. Rows of different tables may be mixed in one list; each is
  written as its table is.
- **A CSV file**: `Csv.File(path).Open()` gives a reader whose fields are text. A field
  that is empty is null.

```csharp
using CsvReader csv = Csv.File("items.csv").Open();   // Id,Name / 1,Anvil / 2,

Mapper.WriteAll(csv, json.To(writer));   // [{"Id":"1","Name":"Anvil"},{"Id":"2","Name":null}]
```

A reader on one result is fast through the same loop as any other source. For
a loop of your own, ask for the method once with a sample of the shape:

```csharp
Action<DbDataReader, Utf8JsonWriter> write = json.For(reader);

writer.WriteStartArray();

while (reader.Read())
{
    write(reader, writer);
}

writer.WriteEndArray();
```

`Names(reader)` is the columns of the reader, for a header line. A column the
target has no way to write at all (a list in a target without `Collection`) is
left out and listed by `Unwritten(reader)`.

`Mapper.Write` of a table, or `Mapper.WriteAll` of a single row or reader of one row, is an
`InvalidOperationException` that says which to use: "A DataTable holds many
items. Use WriteAll." and "A DataRow is one item. Use Write."

A `DataRow` or a reader that is a member of an object, or a value of a
dictionary, is left out and listed by `Unwritten`. One held in an `object` is
left out too, but cannot be listed: what an `object` holds is only known when
it is written.

## Your own sources

An item of a [source of your own](sources.md) is written value by value through
the source: the values it has, in the order it lists them, under its own names.
This needs the source to list its names (`Names`), since the method is made
before any item is read. Without them the engine says so:

```
the line's fields are not known before an item is read, so JsonTarget cannot write them. Give the source its Names.
```

Where the source is not registered, `Item` and `Items` of `Source<TItem>` wrap
what you hold so that the output can be written from it:

```csharp
NamedLineSource people = new(new Field("Id", 0, 4), new Field("Name", 4, 12), new Field("Born", 16, 10), new Field("Score", 26, 8));
string ada = "42  Ada         1815-12-10123.5   ";

Mapper.Write(people.Item(ada), json.To(writer));                 // {"Id":"42","Name":"Ada","Born":"1815-12-10","Score":"123.5"}
Mapper.WriteAll(people.Items([ada, ada]), csv.To(line));         // two lines: 42,Ada,1815-12-10,123.5
Action<string, Utf8JsonWriter> write = people.For(json);
```

`NamedLineSource` is the one of [Your own sources](sources.md#source-members).
The values are what the source reads: this source reads text, so the JSON has
numbers as strings. A source that reads an `int` has a number. The method is
kept in the source instance, for each target.

A source that is registered with `Mapper.AddSource` is reached through the
target, like any other type:

```csharp
public sealed class Badge(int id, string label)
{
    public int Id => id;

    public string Label => label;
}

public sealed class BadgeSource : Source<Badge>
{
    protected override IReadOnlyList<string>? Names => ["Id", "Label"];

    protected override SourceValue<Badge>? Find(IReadOnlyList<string> names) => names[0] switch
    {
        "Id" => Of(static badge => badge.Id, "The id"),
        "Label" => Of(static badge => badge.Label, "The label"),
        _ => null,
    };
}

Mapper.AddSource(new BadgeSource());

Mapper.Write(new Badge(3, "Visitor"), json.To(writer));   // {"Id":3,"Label":"Visitor"}
```

A badge that is a member of another object is written by its source too, under
the member's name with `Nested`, and left out without it. The source's values
are what is written: a public `Hidden` property of the class that `Find` does
not answer for is not.

An object of the item type inside an item is read through the same source,
whether the source is registered or not.

A read that fails is reported as for mapping, through the source's `Failed`.
The description says what was being written: `Field 'Boom' could not be written
as 'Boom'`.

## An output of your own

`target.To(writer)` writes to a writer you made. An output of your own makes
the writer itself, and gives back what it finished with: text, a file, a
response. It derives from `Output<TWriter, TName, TResult>`, made with the
target that writes, and has two members to override:

```csharp
public abstract class Output<TWriter, TName, TResult> : Output<TResult>
{
    protected Output(Target<TWriter, TName> target);

    protected abstract TResult Write(Writable<TWriter> items);
    protected abstract Task<TResult> WriteAsync(Writable<TWriter> items, CancellationToken cancellationToken);
    protected virtual ValueTask Written(TWriter writer, CancellationToken cancellationToken);
}
```

`Mapper.Write` and `Mapper.WriteAll` call `Write`, and `Mapper.WriteAllAsync`
calls `WriteAsync`. Each makes or takes a writer, has the items written to it
with `items.WriteTo(writer)` (or `items.WriteToAsync(writer, cancellationToken)`),
finishes, and returns the result. The output does not see the type of the items:
the engine has already chosen the method of the target that writes them, and
`Writable<TWriter>` is what carries it. With the CSV target above, an output
that gives the lines as text:

```csharp
public sealed class CsvText(CsvTarget target) : Output<CsvLine, string, string>(target)
{
    protected override string Write(Writable<CsvLine> items)
    {
        CsvLine line = new();
        items.WriteTo(line);
        return line.Text.ToString();
    }

    protected override async Task<string> WriteAsync(Writable<CsvLine> items, CancellationToken cancellationToken)
    {
        CsvLine line = new();
        await items.WriteToAsync(line, cancellationToken);
        return line.Text.ToString();
    }
}

CsvText output = new(new CsvTarget());

string one = Mapper.Write(order, output);          // "7,Ada,London,Main St,25.5,\n"
string many = Mapper.WriteAll(orders, output);     // a line for each order
string awaited = await Mapper.WriteAllAsync(reader, output, cancellationToken);
```

- **One output serves every call, on any thread**, as long as it keeps nothing of
  a call in its own fields: the writer made inside `Write` is the call's own.
  Make the output once and keep it.
- **A `Writable` is valid for the call that was handed it.** The engine uses
  it again for the next call on the thread, so do not keep it, and do not
  hand it to another thread.
- **`WriteToAsync` reads a reader or an async sequence without blocking** and
  calls `Written(writer, cancellationToken)` after each item, so that an output
  that sends on what it holds (the JSON stream output does, at about 16 KB) can
  keep memory flat. The default does nothing. The elements of a list, an array
  or another sequence in memory, the rows of a table and the items of a source
  get the same call after each.
- **A failure** leaves the writer to the output: clear it away in `Write`
  before the exception goes on.

The JSON outputs are written this way, on this public contract:
`Json.ToText()`, `Json.ToUtf8()`, `Json.To(stream)` and `Json.To(bufferWriter)`.

## For a loop of your own

`Mapper.Write` looks the method up in the target on each call. For a loop, ask for it
once:

```csharp
Action<Order, Utf8JsonWriter> write = json.For<Order>();

writer.WriteStartArray();

foreach (Order order in orders)
{
    write(order, writer);
}

writer.WriteEndArray();
```

`For<Order>()` gives the same delegate each time. It writes what `Mapper.Write`
writes. For a type that does not say what it holds (a reader, a row) `For<T>()`
looks the shape up on each call; `For(sample)` looks it up once.

`TryFor` asks first whether a sample is needed:

```csharp
if (json.TryFor(out Action<T, Utf8JsonWriter>? write))
{
    // The type says what it holds: write is the method For<T>() gives.
}
else
{
    // A row, a record of a reader, an item declared as object: its shape is
    // only known from an item. Wait for the first one and use For(sample).
}
```

It is false for exactly those types, and throws what `For<T>()` throws for a
type that cannot be written at all (a value with no put that takes it, a
source without `Names`, a table, which is many items).

## What it costs

- **A put is a direct call** where the delegate is a `static` method, or a
  method of an object (also an extension method closed over its first argument,
  and a virtual method, which is called virtually). Any other delegate is
  called through `Invoke`: a multicast delegate, one from
  `Expression.Compile`, one on a struct. A lambda that does not capture is a
  method of an object. Both are fast; the direct call can be inlined.
- **Nothing is looked up for each value.** Puts, names and the methods of nested
  objects are constants of the compiled method. A name is made once, when the
  method is compiled.
- **A nested object is one more method call**, to the target's own method for
  its type.
- **A value declared as `object` costs a lookup** of the method for the class it
  holds, and so does each entry of a dictionary (the name of the key is
  looked up in a cache of the target, and the key function runs once for each
  distinct key, up to 1,024 of them for each table of keys; after that it runs for
  each write).
- **`Includes`, `NameOf` and the open puts cost nothing when a value is
  written.** They are asked while a method is compiled; a target that overrides
  or registers none of them compiles and runs the same code as one that has no such member.
- **A list or an array is walked without an enumerator**; any other sequence by
  its own enumerator.
- **Compiling takes a lock** in the target, once for each type, and is safe
  from many threads. A hit does not take one.
- **A graph is checked for depth** at the entry of the method of each object,
  collection and dictionary, not for each value: the method is handed how deep
  it is and compares that with the target's limit, which is a constant of the
  method whatever number the target was given. The stack is looked at as well:
  for the outermost item and at every 16th level, and on every level of an
  object of more than 16 values, whose method takes more of the stack.

## Limits

- **The source decides what is written.** An item is written as its source has
  it: the readable members of a class, the columns of a row, the keys of a
  dictionary, the names a user source lists. A join comes out flat, a row for
  each line. Parents with their children are written by mapping to objects
  first (see [Folding](folding.md)) and writing those.
- **Static types**, except for `object`. A member declared as a base class is
  written as that class.
- **No cycles, and 1,000 levels unless the target says otherwise.** A graph
  that contains itself fails with an `InvalidOperationException`: "The objects
  are nested too deep to write. A graph with a cycle cannot be written." The
  same happens to a graph that is only very deep: more than 1,000 objects,
  collections and dictionaries inside one another, or more than the `maxDepth`
  the target gave its constructor (see
  [Names, keys and depth](#names-keys-and-depth)). The levels are counted from
  each item that `Write` or `WriteAll` writes, the item included; a single
  value is no level, and neither is the collection that `WriteAll` writes
  around its items. The limit is the same on every runtime and for every size
  of stack: as many levels as it says are written, the next one fails, and
  nothing of it is given to the writer. Where the stack would run out before
  that (a thread with a small stack, a write that begins deep in one, a limit
  higher than the stack holds) the write fails with the same message. That is
  a safeguard and not a promise: a method asks the runtime whether what is
  left of the stack is sufficient
  (`RuntimeHelpers.EnsureSufficientExecutionStack`), and it asks once it has
  been entered, so a stack that cannot hold the method of one very large
  object (tens of kilobytes for an object of 1,000 values) runs out all the
  same. A failure that passes a row on its way out is reported by the row,
  as any failure in a row is: the exception names the column, and this one is
  the innermost. An item of a source of your own reports it in the same way,
  through the source's `Failed`, naming the value. A write that a put starts
  with `Mapper.Write` counts from its own item.
- **Names and what is skipped are the target's say.** A target renames or skips
  the members of an object by overriding `NameOf` and `Includes`; the engine
  knows no attribute for it. The columns of a row, the keys of a dictionary and
  the names of a source of your own are not members and are not asked about. A
  source that does not list a value does not have it written.
- **`TWriter` should be a class.** A struct is passed by value to each put.
- **A struct method group** given as a put is called through its own copy: the
  target's field is not updated.
- **A reader or a row met as a value** under a name is left out: listed by
  `Unwritten` where its type says what it is, and not listed where it is held
  in an `object`.
- **A source without `Names`** cannot be written. A `Source<string>` that is
  not registered reads each item through its source, never as the text it is;
  its values, which are text too, are single values like any other.
- **A type that is one value although it has properties** (a `Uri`, a `Type`, a
  `CultureInfo`; rule 8) is written as the object of its properties by a target
  that has no put for it, for `string` or for `object`. The properties of a
  `Type` and of a `CultureInfo` lead back to it, so that write fails.
- **No async form** in `Target` itself: `Mapper.WriteAllAsync` reads a
  reader or an async sequence without blocking, and sends any items on without
  blocking where the output does (`Json.To(stream)`,
  `Csv.To(stream)` and `Csv.ToFile(path)` are).

[Back to the README](../README.md)
