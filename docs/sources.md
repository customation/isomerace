# Your own sources

A source says which values an item has and how each is read. The engine does
the rest: it decides what a target is built from, converts each value to the
type its member has, folds items into parents with children, and writes the
method. A source of your own works with everything that is described in the
other documents.

An item is whatever you have many of: a line of text, a JSON element, a
record from a library the engine knows nothing about. A source is a class
derived from `Source<TItem>`.

```csharp
public abstract class Source<TItem>
{
    protected internal abstract SourceValue<TItem>? Find(IReadOnlyList<string> names);
}
```

`Find` is the one thing a source must have. It is called while a method is
compiled, never for each item, with the names a member answers to: its own
name and its aliases, with the prefix in front for a nested object or a
collection element. It returns the value the first usable name refers to, or
null.

## Two styles

**Values known by name up front.** A fixed-width line has fields, and each
field has a name, a position and a width. `Find` looks the name up in the
layout the source holds.

```csharp
public readonly record struct Field(string Name, int Start, int Width);

public class LineSource(params Field[] layout) : Source<string>
{
    protected Field[] Fields => layout;

    public override string Description => "the line's fields";

    protected override SourceValue<string>? Find(IReadOnlyList<string> names)
    {
        foreach (string name in names)
        {
            foreach (Field field in layout)
            {
                if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return Of<Field, string>(Text, field, $"Field '{field.Name}' at {field.Start}")
                        .Unless(IsBlank, field)
                        .Or<Field, int>(ToInt, field)
                        .Or<Field, decimal>(ToDecimal, field);
                }
            }
        }

        return null;
    }

    private static string Text(string line, Field field) => line.Substring(field.Start, field.Width).Trim();

    private static bool IsBlank(string line, Field field) => Text(line, field).Length == 0;

    private static int ToInt(string line, Field field) => int.Parse(Text(line, field), CultureInfo.InvariantCulture);

    private static decimal ToDecimal(string line, Field field) => decimal.Parse(Text(line, field), CultureInfo.InvariantCulture);
}

LineSource people = new(new("Id", 0, 4), new("Name", 4, 12), new("Born", 16, 10), new("Score", 26, 8));

Person ada = people.Map<Person>("42  Ada         1815-12-10123.5   ");   // Id 42, Name "Ada", Born 1815-12-10, Score 123.5
```

**Values probed for in each item.** A JSON object has whatever properties it
turns out to have. Every name is a candidate, and the read says whether the
item has it. The names go with the value as its argument.

```csharp
public sealed class JsonSource : Source<JsonElement>
{
    public JsonSource()
    {
        Convert<JsonElement, int>(static element => element.GetInt32());
        Convert<JsonElement, long>(static element => element.GetInt64());
        Convert<JsonElement, decimal>(static element => element.GetDecimal());
        Convert<JsonElement, double>(static element => element.GetDouble());
        Convert<JsonElement, bool>(static element => element.GetBoolean());
        Convert<JsonElement, Guid>(static element => element.GetGuid());
        Convert<JsonElement, DateTime>(static element => element.GetDateTime());
        Convert<JsonElement, string>(static element => element.GetString()!);
        Convert<JsonElement, IEnumerable<JsonElement>>(static element => element.EnumerateArray());
    }

    public override string Description => "the properties of the JSON object";

    public override bool PrefixedValues => false;

    protected override SourceValue<JsonElement>? Find(IReadOnlyList<string> names)
        => Try<PropertyNames, JsonElement>(Property, new PropertyNames(names), $"Property '{Camel(names[0])}'");

    private static bool Property(JsonElement item, PropertyNames names, out JsonElement value)
    {
        if (item.ValueKind == JsonValueKind.Object)
        {
            foreach (string name in names.List)
            {
                if (item.TryGetProperty(Camel(name), out value) && value.ValueKind != JsonValueKind.Null)
                {
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}

public sealed class PropertyNames(IReadOnlyList<string> names) : IEquatable<PropertyNames>
{
    public IReadOnlyList<string> List => names;

    public bool Equals(PropertyNames? other) => other != null && names.SequenceEqual(other.List);

    public override bool Equals(object? obj) => Equals(obj as PropertyNames);

    public override int GetHashCode() => names[0].GetHashCode();
}

JsonSource json = new();

Person person = json.Map<Person>(JsonDocument.Parse("""{"name":"Ada","age":36,"home":{"city":"London"}}""").RootElement);
```

Here the item is the value of its own properties: a property is a
`JsonElement` again, so an object inside an object, and an array of them, are
read by the source's own method (see [how a value becomes what a member
wants](#how-a-value-becomes-what-a-member-wants)). `PrefixedValues` is false
because `Find` has a value for every name, so nothing can be told from
prefixes.

## Source members

**`Description`** says what the values are, for messages: "the line's
fields". The default is "the values of" and the item's type.

**`Find(names)`** as above.

**`Names`** lists every value name in the source's order, for sources that know
them before an item is read. A tuple is then filled by position, and a single
value (`Map<int>(line)`) is the first value. Without it, a single value is the
item itself, and only an object is filled value by value.

```csharp
public sealed class NamedLineSource(params Field[] layout) : LineSource(layout)
{
    protected override IReadOnlyList<string>? Names => [.. Fields.Select(column => column.Name)];
}

NamedLineSource named = new(new("Id", 0, 4), new("Name", 4, 12));

(int, string) pair = named.Map<(int, string)>("42  Ada         ");   // (42, "Ada")
int id = named.Map<int>("42  Ada         ");                         // 42
```

**`ReadsInOrder`** is true for a source whose values can be read only once
and in their order, as a reader in sequential mode. The engine then reads in
the order given by `At` on each value, whatever order the target has its
members in.

```csharp
public sealed class LetterSource : Source<string>
{
    public List<string> Log { get; } = [];

    public override bool ReadsInOrder => true;

    protected override SourceValue<string>? Find(IReadOnlyList<string> names)
    {
        int index = Array.FindIndex(["A", "B", "C"], letter => string.Equals(letter, names[0], StringComparison.OrdinalIgnoreCase));

        return index < 0
            ? null
            : Of(line =>
            {
                Log.Add(names[0]);
                return line.Substring(index, 1);
            }, $"Position {index}").At(index);
    }
}

// Letters has C, B and A, in that order; the values are still read as A, B, C.
Letters result = new LetterSource().Map<Letters>("xyz");   // A "x", B "y", C "z"
```

**`PrefixedValues`** is true (the default) when `Customer` may be built from
`CustomerName` and `CustomerId`. False for a source whose `Find` answers every
name.

**`Folds`** is true when many items can fold into fewer objects: see
[Folding](#folding-and-streaming).

**`Convert<TFrom, T>(convert)`** registers how a value this source reads
becomes another type. Call it in the constructor. It is used for a value of
exactly `TFrom`.

**`Failed(error, what)`** says what to throw when reading a value fails: see
[Failures](#failures).

**`Of`** and **`Try`** describe a value:

```csharp
protected static SourceValue<TItem> Of<T>(Func<TItem, T> read, string description);
protected static SourceValue<TItem> Of<TArgument, T>(Func<TItem, TArgument, T> read, TArgument argument, string description);
protected static SourceValue<TItem> Try<T>(TryRead<TItem, T> read, string description);
protected static SourceValue<TItem> Try<TArgument, T>(TryRead<TItem, TArgument, T> read, TArgument argument, string description);
```

`Of` reads a value the item always has; a read that gives a null reference
is a missing value. `Try` is for a value an item may not have: it returns
false, or gives null, when there is none. The description starts an error
message: "Field 'Born' at 16".

An argument is what the read is given besides the item, fixed when the value
is described: a field, a key, an offset. It saves a lambda that captures.

**`Map`, `MapAll`, `Stream` and `For`** run the source:

```csharp
Person one = people.Map<Person>(line);                  // null gives null
Person existing = people.Map(line, new Person());       // sets the members, returns the object
List<Person> all = people.MapAll<Person>(lines);        // folds where the source folds
IEnumerable<Person> lazy = people.Stream<Person>(lines);
Func<string, Person> map = people.For<Person>();        // for a loop of one's own
```

A method is compiled for each target type on first use and kept in the source
instance. `For` gives that method. `Map` looks it up on each call, so a loop
that maps many items takes `For` once.

## What a value is

`SourceValue<TItem>` is one value a source has. It is immutable: each of its
methods gives a new one.

```csharp
Of<Field, string>(Text, field, "Field 'Born'")
    .Unless(IsBlank, field)          // missing when IsBlank(line, field) is true
    .Or<Field, int>(ToInt, field)    // read this way when a member wants exactly int
    .At(3);                          // the fourth value in the source's order
```

- **`Unless(missing)`** says when the value is missing: a blank field. Every
  `Unless` is asked in the order they were added, before a `Try` is read.
- **`Or<T>(read)`** is another way to read the same value, used when a member
  wants exactly `T`: the field parsed as an int, with no string in between.
  On a value made with `Try`, the `Try` still runs to tell whether the value
  is there, and its result is not used.
- **`At(order)`** is where the value comes in the source's reading order. Use
  it with `ReadsInOrder`.
- **`Description`** and **`Type`** (the type the read gives) are for messages
  and checks.

A value is equal to another that is described the same: the same read, an
equal argument, the same `Unless` and `Or` list, the same order. The
description does not count. The engine relies on this: where it finds one
value twice, it must know it is one. Two calls of `Find` that describe the
same value must therefore give equal values. For that:

- Give the read as a `static` lambda or a method group. Two lambdas written in
  two places are two delegates, even when their text is the same.
- Do not give the read as a method of a struct: each such delegate boxes its
  own copy, so two of them are never equal. Nor make the delegate afresh in
  `Find` from a lambda that captures.
- Give an argument that compares by what it holds: a number, a string, a
  record or struct, a class with `Equals`. A new array each time (a list of
  names) does not: wrap it, as `PropertyNames` above.

A missing value leaves the member as the constructor made it, as a null column
does for rows. A read, or a conversion of one, that gives a null reference is a
missing value. A missing constructor argument gets the type's default. An item
that is null gives `default` of the target.

## How a value becomes what a member wants

For each member the engine asks the value for what the member's type is
(without `Nullable`). The first of these that applies is used:

1. An `Or<T>` of the value with `T` exactly the wanted type.
2. The value's own type is the wanted type, or is assignable to it: the value
   as it is.
3. A `Convert<TFrom, T>` of the source with `TFrom` the value's type and `T`
   the wanted type: the value read and converted.
4. The value's type is `TItem`, and the wanted type is an object (not a
   number, a string, a collection): the value is itself an item, and is mapped
   by this source's own method for the wanted type. A JSON object inside a
   JSON object.
5. The wanted type is an array, a `List<E>`, a `HashSet<E>` or an interface
   they implement, and the value is an `IEnumerable<TItem>` or has a
   `Convert` to one: each element is mapped by this source's own method for
   `E`. `E` may be a number or text: the rules here apply to the element.
6. The first registered `Convert<TFrom, X>` with `TFrom` the value's type,
   from whose `X` the engine has a conversion to the wanted type that is
   fixed when the method is compiled: the value is converted to `X`, and the
   engine does the rest. With `Convert<JsonElement, double>` first, a `float`
   and a `short` member are read through a `double`; a `decimal` member is read
   so only where the source has no `Convert` to `decimal` (rule 3). Registered
   in the other order, the first one the engine can continue from wins; one
   registered for exactly the member's type (rule 3) always wins. An enum
   read by name needs its own `Convert` to the enum.
7. Otherwise the value as it is: the engine looks for a conversion from the
   value's own type, and fails with its usual message if there is none.

Rules 4 and 5 go through the source instance, not through `Mapper`, so a
source that is not registered gives the same results as one that is.

A source without `Names` makes a single value (`json.Map<int>(element)`) from
the item itself, by rule 3 or 6. With `Names` it is the first value.

## Registration

A source is used through its instance. Registering it makes the engine read
every item of its type through it, wherever it is met:

```csharp
public sealed class Ticket(string text)
{
    public string Text => text;
}

public sealed class TicketSource : Source<Ticket>
{
    public override bool PrefixedValues => false;

    protected override SourceValue<Ticket>? Find(IReadOnlyList<string> names) => names[0] switch
    {
        "Text" => Of(static ticket => ticket.Text, "The text"),
        "Length" => Of(static ticket => ticket.Text.Length, "The length"),
        _ => null,
    };
}

MapperSources.Add(new TicketSource());
Ticket ticket = new("hello");

Summary summary = Mapper<Summary>.Map(ticket);                                    // Text "hello", Length 5
List<Summary> all = Mapper<Summary>.MapAll(new List<Ticket> { ticket, new("hi") });
Summary filled = Mapper<Summary>.Map(ticket, new Summary { Text = "old" });
Summary byPair = Mapper<Ticket, Summary>.Map(ticket);
```

Register a source for a type of your own. A type from the framework or
another library is registered for the whole process, so for every use of it.

This holds for `Mapper<TTarget>.Map` and `MapAll`, for the pair
`Mapper<TItem, TTarget>` (`Compiled`, `UnmappedMembers`, `AssertMapped`, and
`Configure` with `Ignore` and `Set`), for a member of type `TItem` of an
object being mapped, which becomes an object member, and for a member
`IEnumerable<TItem>`, `List<TItem>` or `TItem[]`, which becomes a collection of
objects.

- **Exactly `TItem`.** A source is not used for classes derived from it.
- **The last registration wins.** A method already compiled keeps the source
  it was made with, and a pair reads the registry when its method is first
  compiled: register at start-up, before anything is mapped.
- **A registered type is one item**, also when it is a list or a dictionary
  with string keys. Without a source, such a type is read by its elements or
  its keys; with one, it is read as the source says, and `Mapper<T>.MapAll`
  of it says that it is one item. A list of such items is a list of items.
- **Not for `object`.** An `object` is mapped as the class it is; adding a
  source for it is refused.
- **No query projection.** The source's values are delegates, which a query
  cannot hold: `Projection` of a pair with a registered source is a
  `NotSupportedException` that names the value.

## Failures

An exception thrown while a value is read or converted is passed to
`Failed(error, what)`, and what that returns is thrown. `what` is the engine's
own text: the value's description and the member it was read into.

```csharp
Field 'Id' at 0 could not be read into Person.Id (Int32): <the message of the exception ToInt threw>
```

The default throws a `DataException` with `what`, a colon and the error's
message, and the error as its inner exception, as a row source does for a
column. Override `Failed` to say more, for instance which line:

```csharp
protected override Exception Failed(Exception error, string what)
    => new FormatException($"Line {_line}: {what}", error);
```

A failure that was reported already passes through the methods that call each
other (a nested object, an element of an array) as it is, once.

A target that cannot be built from the source is not a read failure. It is
found when the method is made, and `For<T>()` throws it: no usable value for a
member, a type without a conversion, a nested object that cannot be built.
Both a nested object's and a collection element's methods are made with the
outer one, so their errors surface there too. A type that contains itself (a
tree) is the exception: its method is looked up when it is first used.

## Folding and streaming

A source with `Folds => true` folds as rows do: where the item has `LinesId`,
`Lines` is a collection with one element per item, and items with the same
key are one object. See [Folding](folding.md) for the keys.

```csharp
public sealed class ExportSource : Source<string>
{
    public override bool Folds => true;

    // Find as for the fixed-width line above, with the fields Id, Customer, LinesId, LinesProduct, LinesQuantity.
}

List<Order> orders = new ExportSource().MapAll<Order>(lines);
```

Orders come back in the order their keys first came, and the lines of an order
need not come together. A line whose line number is missing holds no line:
`Unless` on a blank field does that.

`Stream` hands each order out as soon as its lines have passed: when the
first line of the next order has been taken, and the last one when the lines
end. Nothing but the order being made is held, and one key for each order
that was handed out.

```csharp
foreach (Order order in new ExportSource().Stream<Order>(lines))
{
    // order.Lines is complete here
}
```

The lines of one order must come together. An order whose key comes again
after it was handed out is an `InvalidOperationException` that names the class
and the key, after the orders before it. A line that cannot be read comes
after the order its key finished. The method is made when `Stream` is called;
the lines are read when the result is enumerated.

A target that collects nothing from the source is mapped item by item, in
`MapAll` and in `Stream`.

## Writing items to a target

A source that lists its `Names` can also be written from: each item goes to a
[target](targets.md), value by value, in the source's order and under its own
names.

```csharp
NamedLineSource people = new(new Field("Id", 0, 4), new Field("Name", 4, 12), new Field("Born", 16, 10), new Field("Score", 26, 8));
JsonTarget json = new();

people.Write("42  Ada         1815-12-10123.5   ", writer, json);    // {"Id":"42","Name":"Ada","Born":"1815-12-10","Score":"123.5"}
people.WriteAll(lines, writer, json);                                 // an array of such objects
Action<string, Utf8JsonWriter> write = people.For(json);              // for a loop of one's own
```

`Write` and `WriteAll` take the item (or items) first, then the writer, then the
target. `For` takes the target and gives the method for an item and a writer. The method is made for each target on first use and kept in the source
instance. A source without `Names` cannot be written, since its values are not
known before an item is read: `For` says so and names the source by its
`Description`. A failing read is reported through `Failed`, with "could not be
written as" and the name in place of the member.

An item of a source that is registered is written by the target itself:
`json.Write(item, writer)`. [Writing to targets of your own](targets.md) has
the rules.

## What it costs

- **A value is read by a direct call** where the delegate is a `static`
  method, or a method of an object (also an extension method closed over its
  first argument, and a virtual method, which is called virtually). Any other
  delegate is called through `Invoke`: a multicast delegate, one from
  `Expression.Compile`, one on a struct. Both are fast; the direct call can
  be inlined.
- **Nothing is looked up for each value.** Delegates, arguments and the
  nested methods are constants of the compiled method.
- **`Map` looks the compiled method up** in a dictionary on each call.
  `For<T>()` once, and then the delegate, is what a loop wants. The cache
  does not lock.
- **Compiling takes a lock** in the instance, once for each target type, and
  is safe from many threads.

## Limits

- A source reads exactly `TItem`: not classes derived from it.
- A pair with a registered source cannot be a query projection.
- `Dictionary` targets are not collected through rule 5.
- Used through its instance, a source that is not registered has no say about
  what an item of an enumerable `TItem` is: such an item read as the value
  itself is a plain list to the engine, which converts it as it converts any
  list. Registered, it is one item.
- A source's values are found when a method is compiled; a value that appears
  later in the items is not seen.

[Back to the README](../README.md)
