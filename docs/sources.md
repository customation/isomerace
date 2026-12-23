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
    protected abstract SourceValue<TItem>? Find(IReadOnlyList<string> names);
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

Person ada = Mapper<Person>.Map(people.Item("42  Ada         1815-12-10123.5   "));   // Id 42, Name "Ada", Born 1815-12-10, Score 123.5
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

Person person = Mapper<Person>.Map(json.Item(JsonDocument.Parse("""{"name":"Ada","age":36,"home":{"city":"London"}}""").RootElement));
```

The library has a `JsonSource` of its own, written this way and on this public
API only. It is [documented here](json.md); the one above is the short form of
the idea.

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
value (`Mapper<int>.Map(source.Item(line))`) is the first value. Without it, a single value is the
item itself, and only an object is filled value by value.

```csharp
public sealed class NamedLineSource(params Field[] layout) : LineSource(layout)
{
    protected override IReadOnlyList<string>? Names => [.. Fields.Select(column => column.Name)];
}

NamedLineSource named = new(new("Id", 0, 4), new("Name", 4, 12));

(int, string) pair = Mapper<(int, string)>.Map(named.Item("42  Ada         "));   // (42, "Ada")
int id = Mapper<int>.Map(named.Item("42  Ada         "));                         // 42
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
Letters result = Mapper<Letters>.Map(new LetterSource().Item("xyz"));   // A "x", B "y", C "z"
```

**`PrefixedValues`** is true (the default) when `Customer` may be built from
`CustomerName` and `CustomerId`. False for a source whose `Find` answers every
name.

**`Includes(member)`** and **`NamesOf(member, names)`** say which members of a
target are read from this source, and under which names: see
[Members by name](#members-by-name).

**`Folds`** is true when many items can fold into fewer objects: see
[Folding](#folding-and-streaming).

**`Convert<TFrom, T>(convert)`** registers how a value this source reads
becomes another type. Call it in the constructor. It is used for a value of
exactly `TFrom`.

**`Convert<TFrom>(conversion)`** is the open form: a conversion to every type
the source cannot name when it is written, such as every enum. Call it in the
constructor too. See [open conversions](#open-conversions).

**`IsNull(item)`** says which item stands for nothing, and **`NotAnObject(item)`**
says which item cannot be read value by value: see
[Items that are not objects](#items-that-are-not-objects).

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

**`Item`, `Items` and `For`** hand the source to the mapper. A source describes
and does not run: `Item` and `Items` wrap what you hold as an
[input](#an-input-of-your-own) that says "this item, read by this source", and
`Mapper<T>` reads it:

```csharp
Person one = Mapper<Person>.Map(people.Item(line));                  // null gives null
Person existing = Mapper<Person>.Map(people.Item(line), new Person());   // sets the members, returns the object
List<Person> all = Mapper<Person>.MapAll(people.Items(lines));       // folds where the source folds
IEnumerable<Person> lazy = Mapper<Person>.Stream(people.Items(lines));
Func<string, Person> map = people.For<Person>();                     // for a loop of one's own
```

A method is compiled for each target type on first use and kept in the source
instance. `For` gives that method. `Mapper<T>.Map` looks it up on each call, so a
loop that maps many items takes `For` once. An item of a source that is
[registered](#registration) needs no wrapper: `Mapper<T>.Map(item)`.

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
missing value. A constructor argument whose value is missing for an item (the read
finds nothing or gives null) gets the default its parameter declares (`int Sides = 3`),
and the type's default where it declares none. A parameter that `Find` has no value
for at all, and that declares no default, cannot be filled: that constructor is not
used, and a type with no other one cannot be built. An item
that is null gives `default` of the target: a null reference, or what the
source's [`IsNull`](#items-that-are-not-objects) says is null.

## How a value becomes what a member wants

For each member the engine asks the value for what the member's type is
(without `Nullable`). The first of these that applies is used:

1. An `Or<T>` of the value with `T` exactly the wanted type.
2. A `Convert<TFrom, T>` of the source with `TFrom` the value's type and `T`
   the wanted type: the value read and converted. This includes a conversion of
   a type to itself, or to a type it is assignable to (`Convert<TItem, TItem>`,
   `Convert<TItem, object>`): the source that registers one means it, so it is
   applied where the value would otherwise be handed on as it is. The same goes
   for the elements of a collection of the source's own items: where the wanted
   element type is `TItem` itself, an exact `Convert<TItem, TItem>` is applied
   to each element, also where the member is an `IEnumerable<TItem>` that the
   source has a `Convert` to: the elements are then converted and the member
   holds a list of them. An element wanted as an interface or an abstract class
   that `TItem` implements gets the exact `Convert<TItem, thatType>` if there
   is one, and else is the item as it is. The same holds for the root: mapping
   to `TItem` where that is a struct, or to such an interface, gives the item
   or its exact conversion.
3. The value's own type is the wanted type, or is assignable to it: the value
   as it is.

   3b. An open `Convert<TFrom>(conversion)` of the source with `TFrom` the
   value's type, when rule 2 found none: each is asked in the order they were
   registered, with the wanted type, and the first that gives a delegate is
   used. See [open conversions](#open-conversions).
4. The value's type is `TItem`, and the wanted type is an object (not a
   number, a string, a collection, and not a type the source converts an item
   to, by rule 2 or an open conversion of rule 3b: that is one value, made by
   the conversion, whatever members the type has): the value is itself an item,
   and is mapped by this source's own method for the wanted type. A JSON object
   inside a JSON object.
5. The wanted type is an array, a `List<E>`, a `HashSet<E>` or an interface
   they implement, and the value is a sequence of items or has a `Convert` to
   one: each element is mapped by this source's own method for `E`. `E` may be
   a number or text: the rules here apply to the element. A sequence of items is
   an `IEnumerable<TItem>`, or a struct that `foreach` takes and that gives
   `TItem` (see [Sequences without an allocation](#sequences-without-an-allocation)).
   Where several conversions of the value's type make one, the first registered
   is used.
6. The wanted type is a `Dictionary<TKey, V>`, an `IDictionary<TKey, V>` or an
   `IReadOnlyDictionary<TKey, V>`, and the value is a sequence of entries
   (`KeyValuePair<TKey, TItem>`, in the same two forms as rule 5) or has a
   `Convert` to one: a `Dictionary<TKey, V>` is built, each entry's key as it
   is and each value mapped by this source's own method for `V`, as an element
   is by rule 5. See [Dictionaries](#dictionaries).
7. The first registered `Convert<TFrom, X>` with `TFrom` the value's type,
   from whose `X` the engine has a conversion to the wanted type that is
   fixed when the method is compiled: the value is converted to `X`, and the
   engine does the rest. With `Convert<JsonElement, double>` first, a `float`
   and a `short` member are read through a `double`; a `decimal` member is read
   so only where the source has no `Convert` to `decimal` (rule 2). Registered
   in the other order, the first one the engine can continue from wins; one
   registered for exactly the member's type (rule 2) always wins. An enum
   read by name needs its own `Convert` to the enum, or an open conversion
   (rule 3b).
8. Otherwise the value as it is: the engine looks for a conversion from the
   value's own type, and fails with its usual message if there is none.

Rules 4 to 6 go through the source instance, not through `Mapper`, so a
source that is not registered gives the same results as one that is.

### Open conversions

`Convert<TFrom, T>` names the type it converts to, which is no help for a type
that is not known when the source is written. An enum is such a type, and so
is a dictionary of any value type. The open form is asked instead:

```csharp
protected void Convert<TFrom>(Func<Type, Delegate?> conversion);
```

When a member wants a type `W`, the value's type is exactly `TFrom`, and no
`Convert<TFrom, W>` is registered, each open conversion for `TFrom` is asked,
in the order they were registered, with `W`. The first that returns a delegate
is used; one that returns null does not convert to `W`, and the next is asked.
The delegate must be a `Func<TFrom, W>`: anything else is an
`InvalidOperationException` when the method is compiled, that names the
source, `TFrom`, `W` and what was returned.

It is asked while a method is compiled, once for each value type and wanted
type in each method compiled (a nested type has a method of its own and may be
asked again there), never for each item. `W` is never `Nullable<T>`: a
`Level?` member asks for `Level`. What it returns is called as any other
conversion is, with a direct call where the delegate allows one. Give the same
delegate for the same type each time, as a `static` method group does, so that
two descriptions of one value stay equal.

An answer takes the place of what the engine would do after an exact
conversion. A source that answers for an object or a list reads that type
itself, instead of rules 4 to 6. That is the source's say.

This source reads settings written as `status=paid;retries=3`, with every
enum by its name, ignoring case:

```csharp
public enum Status { New = 1, Paid = 2, Shipped = 3 }

[Flags]
public enum Rights { None = 0, Read = 1, Write = 2 }

public sealed class Settings
{
    public Status Status { get; set; }
    public Rights? Rights { get; set; }
    public int Retries { get; set; }
}

public sealed class SettingsSource : Source<string>
{
    private static readonly MethodInfo EnumerationMethod = typeof(SettingsSource).GetMethod(nameof(Enumeration), BindingFlags.NonPublic | BindingFlags.Static)!;

    public SettingsSource()
    {
        Convert<string, int>(static text => int.Parse(text, CultureInfo.InvariantCulture));
        Convert<string>(ToEnum);
    }

    public override bool PrefixedValues => false;

    protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        => Try<string, string>(Setting, names[0].ToLowerInvariant(), $"Setting '{names[0]}'");

    private static bool Setting(string line, string key, out string value)
    {
        foreach (string part in line.Split(';'))
        {
            string[] pair = part.Split('=');

            if (pair.Length == 2 && pair[0] == key)
            {
                value = pair[1];
                return true;
            }
        }

        value = null!;
        return false;
    }

    private static Delegate? ToEnum(Type wanted)
        => wanted.IsEnum
            ? EnumerationMethod.MakeGenericMethod(wanted).CreateDelegate(typeof(Func<,>).MakeGenericType(typeof(string), wanted))
            : null;

    private static T Enumeration<T>(string text)
        where T : struct, Enum
        => (T)Enum.Parse(typeof(T), text, ignoreCase: true);
}

Settings settings = Mapper<Settings>.Map(new SettingsSource().Item("status=paid;rights=read, write;retries=3"));
// Status Paid, Rights Read | Write, Retries 3
```

`Retries` is rule 2 (`Convert<string, int>`), and the two enums are rule 3b.
A setting that is not in the line is a missing value, so `Status` stays 0 and
`Rights` stays null. The library's own `JsonSource` uses the open form for
enums and for the number types the engine has no conversion for; its arrays and
objects are struct sequences (rules 5 and 6), and its `Uri`, `Version` and
`JsonElement` are exact conversions.

A source without `Names` makes a single value (`Mapper<int>.Map(json.Item(element))`) from
the item itself, by rule 2 or 7. With `Names` it is the first value.

A type the source converts an item to (rule 2, or an open conversion that
answers for it) is a single value too, however many members it has: as the root
(`Mapper<Uri>.Map(source.Item(item))`, `MapAll`, `Stream`, `For`), as an element of a list, an array
or a set, as a member and as the value of a dictionary, it is made by the
conversion and not built from members, and an item that is no object is not
refused for it (`NotAnObject` is asked only where an object is built from
values). The question is asked once for each type in each method compiled, never for each item.
An item that is null gives null where the type has one, and is read as any other
item where it has none, so the conversion says what is wrong. Filling an
existing object of such a type is refused, as for any single value. A source
that lists its `Names` is not changed by this.

### Dictionaries

A source says how an item becomes a collection by converting it to a sequence
of items (rule 5); it says how an item becomes a dictionary by converting it to
a sequence of entries, `KeyValuePair<TKey, TItem>`:

```csharp
Convert<Node, IEnumerable<KeyValuePair<string, Node>>>(node => node.Entries());
```

A member, a root, an element or a dictionary value that wants a
`Dictionary<string, V>` (also as `IDictionary` or `IReadOnlyDictionary`) then
gets a `Dictionary<string, V>`: each entry's key as it is, each value made by
the source's own method for `V`, exactly as an element of a list is made. `V`
may be a number, a text, an object, a nullable, a list, another dictionary, or
`TItem` itself (through `Convert<TItem, TItem>` where the source has one).

- An exact conversion to the dictionary type, the value as it is, and an open
  conversion that answers for it all come before this rule, so that a source
  that answers for a dictionary type itself keeps doing so.
- A key that comes twice: the later entry wins.
- A value that fails is named by its key: `The entry 'b' could not be read as
  Int32: <the reason>`, an `InvalidOperationException` that the member's read
  then reports with the value and the member named. A failure the source has
  reported already (an object's own member that failed) passes as it is. A
  failure while the sequence itself is read names the key last read, or says
  `The entries could not be read: <the reason>` when there is none.
- A conversion that returns a null reference gives a missing value, as for
  collections. A value item that is null is null where `V` has a null, and
  otherwise is read as any other item: for a `Dictionary<string, int>` the
  entry fails, as a null in a `List<int>` does.
- Only these three dictionary types are built, and only with the key type of the
  sequence's entries. Other types (`SortedDictionary`, `ConcurrentDictionary`,
  the immutable ones) and a `TKey` that differs are left to the rules after it.

### Sequences without an allocation

A sequence of items (or of entries) is an `IEnumerable<TItem>` exactly, or a
struct that `foreach` takes: a public instance `GetEnumerator()` without
parameters whose result implements `IEnumerator<TItem>`, as a struct or as a
class. A public instance property `int Count` sizes the collection. The first
registered conversion from the value's type whose result is one of these is the
sequence.

```csharp
public readonly struct Elements(Node node)
{
    public int Count => node.Children.Length;
    public Enumerator GetEnumerator() => new(node.Children);

    public struct Enumerator(Node[] children) : IEnumerator<Node>
    {
        private int _index = -1;
        public Node Current => children[_index];
        object IEnumerator.Current => Current;
        public bool MoveNext() => ++_index < children.Length;
        public void Reset() => _index = -1;
        public void Dispose() { }
    }
}

Convert<Node, Elements>(static node => new Elements(node));
```

For a struct sequence the engine does not box the struct, does not allocate a
struct enumerator and calls `MoveNext` and `Current` directly: the compiled
method holds the struct, takes its enumerator and calls a helper that is
generic over the enumerator type, which loops, names a failing element by its
place and disposes the enumerator. The same helpers build lists, arrays, sets
and dictionaries. The types need not be public. A struct sequence cannot be
null, so nothing is tested. A source that registers `IEnumerable<TItem>` keeps
the interface path as it was. A value that is itself a struct sequence (a
`Find` that describes a value of that type) is enumerated the same way.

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

Mapper.AddSource(new TicketSource());
Ticket ticket = new("hello");

Summary summary = Mapper<Summary>.Map(ticket);                                    // Text "hello", Length 5
List<Summary> all = Mapper<Summary>.MapAll(new List<Ticket> { ticket, new("hi") });
Summary filled = Mapper<Summary>.Map(ticket, new Summary { Text = "old" });
Summary byType = Mapper<Summary>.Map<Ticket>(ticket);   // the same, with the item's type written out
```

Register a source for a type of your own. A type from the framework or
another library is registered for the whole process, so for every use of it.

This holds for `Mapper<TTarget>.Map` and `MapAll`, for the pair
`Mapper<TItem, TTarget>` (`UnmappedMembers`, `AssertMapped`, and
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
other (a nested object, an element of an array) as it is, once. An element of
an array, a list or a set that fails without having been reported (a number
that is no number) is named by its place, and the member's read then reports
that as usual:

```csharp
Property 'scores' could not be read into Result.Scores (List`1): The element at index 2 could not be read as Int32: <the message of the exception>
```

An element that is an object reports its own failure, which names the member
that failed in it, and the collection does not add to that.

A target that cannot be built from the source is not a read failure. It is
found when the method is made, and `For<T>()` throws it: no usable value for a
member, a type without a conversion, a nested object that cannot be built.
Both a nested object's and a collection element's methods are made with the
outer one, so their errors surface there too. A type that contains itself (a
tree) is the exception: its method is looked up when it is first used.

## Items that are not objects

Two questions about an item are the source's to answer. Both have a default
that fits an item that is a reference: null is null, and any item can be read
value by value.

```csharp
protected virtual bool IsNull(TItem item) => item is null;
protected virtual string? NotAnObject(TItem item) => null;
```

**`IsNull`** is for a source whose items are structs (a JSON element that is JSON
null), or whose library has a null object of its own. Where the engine asks
whether an item is a null reference, it asks `IsNull` instead: at the start of
the method for a target, of a fill and of a fold, and so for a nested object and
for each element of a collection. A null item gives `default` where the wanted
type has a null (a reference type, or a `Nullable<T>`); `Map(item, target)` with
one leaves the target alone, `MapAll` and `Stream` give null for it. Where the
wanted type has no null (`int`, a struct) the item is read as any other, so the
source's own read or conversion says what is wrong with it. A member whose nested
object or collection comes out null is left as the constructor made it, and an
element of a collection that is null is a null element. So is a value that a
member reads: where the member's type has a null (a reference type, or a
`Nullable<T>`), an item that is null is no value, and the source's conversion
is not called for it. The member is left as the constructor made it, and a
constructor parameter gets the default it declares, else the type's default. A
null reference is null whatever `IsNull` says, and is never passed to it.
`IsNull` is asked for the items that are written through a target (`Mapper.Write`,
`Mapper.WriteAll`, `For(target)`) too, after the test for a null reference: a null item is
written as a null reference is, as the target's null put for an element (`PutNullElement`)
and for a root. A source that does not override `IsNull` has nothing added to the
method that writes.

**`NotAnObject`** gives the reason an item cannot be read value by value, in
words, or null when it can. It is asked after `IsNull`, at the start of every
method that builds an object from the values of an item (the root of
`Mapper<T>.Map`, a member that is an object, an element of a collection of objects, a
fill, a fold), and a text means the item is refused: nothing is read from it.
A struct without settable members is refused the same way. The methods that read
the item as a single value or as a collection do not ask.

A refusal is reported through `Failed`, once. A member's, and an element of a
collection member's, with the value and the member named; the root's as the type
that could not be read:

```csharp
Property 'Next' could not be read into Node.Next (Node): A record is wanted, and this is a Number.
Node could not be read: A record is wanted, and this is a Number.
```

Both are asked for each item, and only by a source that overrides them: for a
source that does not, the compiled method is the one it was before.

This source reads a tree of values that are structs: a cell is a number, a
text, a record or a list, and a cell of no kind is null.

```csharp
public enum CellKind { Null, Number, Text, Record, List }

public readonly record struct Cell(CellKind Kind, object? Payload);

public sealed class Node
{
    public string? Name { get; set; }
    public Node? Next { get; set; }
    public List<Node?> Kids { get; set; } = [];
}

public sealed class CellSource : Source<Cell>
{
    public CellSource()
    {
        Convert<Cell, string>(static cell => cell.Kind == CellKind.Text ? (string)cell.Payload! : throw Wrong("A text", cell));
        Convert<Cell, IEnumerable<Cell>>(static cell => cell.Kind switch
        {
            CellKind.List => (Cell[])cell.Payload!,
            CellKind.Null => null!,
            _ => throw Wrong("A list", cell),
        });
    }

    public override bool PrefixedValues => false;

    protected override bool IsNull(Cell item) => item.Kind == CellKind.Null;

    protected override string? NotAnObject(Cell item)
        => item.Kind == CellKind.Record ? null : $"A record is wanted, and this is a {item.Kind}.";

    protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
        => Try<string, Cell>(Member, names[0], $"Property '{names[0]}'");

    private static bool Member(Cell item, string name, out Cell value)
    {
        foreach ((string key, Cell member) in (IEnumerable<(string, Cell)>)item.Payload!)
        {
            if (string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
            {
                value = member;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static Exception Wrong(string wanted, Cell cell) => new FormatException($"{wanted} is wanted, and this is a {cell.Kind}.");
}

Node node = Mapper<Node>.Map(new CellSource().Item(cell));   // a null cell gives null; a cell that is no record fails
```

A `next` that is a null cell leaves `Next` null, a `kids` element that is a null
cell is a null element, and a `next` that is a number fails with the first
message above. Without the two overrides a null cell would be an object
without values, and a number would be read as one.

## Members by name

The engine looks for the value of a member under the member's own name and the
names its `[SourceName]` attributes give. A source for a format with naming
attributes of its own, or its own way to leave a member out, says so with two
members:

```csharp
protected virtual bool Includes(MemberInfo member) => true;
protected virtual IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names) => names;
```

When a method is compiled, the engine asks `Includes` for each property or
field it would read: one that is set, one passed to a constructor parameter of
the same name (also a property that has no setter), a nested object, a collection
member, a member that makes up a key. False means the member is not read from this
source at all, and a constructor parameter that matches it is missing: it gets the
default it declares; one that declares none cannot be filled. Then it asks `NamesOf` with
the names the engine has for the member, best first, and looks for the value
under what comes back, in that order, with the prefix of a nested object or of
a collection's element in front as for the engine's own names. An empty list
is the same as `Includes` saying no. For a nested object that is built from the
values named with its name in front, `names` is the member's own name only,
which is all the engine looks for there. A constructor parameter that matches
no member keeps its own name and is not asked about, and neither is the target
of a single value or a tuple.

Both are asked while a method is compiled, never for an item, and only by a
source that overrides one of them: for a source that does not, nothing changes.
The answers belong to the source: another source, or a row, mapped to the same
type afterwards still sees the engine's names.

```csharp
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class FieldAttribute(string name) : Attribute
{
    public string Name => name;
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class SkipAttribute : Attribute;

public sealed class TaggedSource(params string[] keys) : Source<Dictionary<string, string>>
{
    protected override bool Includes(MemberInfo member) => !member.IsDefined(typeof(SkipAttribute));

    protected override IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names)
        => member.GetCustomAttribute<FieldAttribute>() is { } field ? [field.Name, .. names] : names;

    protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> names)
        => names.FirstOrDefault(name => keys.Contains(name)) is { } key
            ? Of<string, string>(Read, key, $"Field '{key}'")
            : null;

    private static string Read(Dictionary<string, string> item, string key) => item[key];
}

public sealed class Person
{
    [Field("full_name")] public string? Name { get; set; }
    [Skip] public string? Password { get; set; }
}

TaggedSource tagged = new("full_name", "Password");
Person person = Mapper<Person>.Map(tagged.Item(new() { ["full_name"] = "Ada", ["Password"] = "x" }));   // Name "Ada", Password null
```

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

List<Order> orders = Mapper<Order>.MapAll(new ExportSource().Items(lines));
```

Orders come back in the order their keys first came, and the lines of an order
need not come together. A line whose line number is missing holds no line:
`Unless` on a blank field does that.

`Stream` hands each order out as soon as its lines have passed: when the
first line of the next order has been taken, and the last one when the lines
end. Nothing but the order being made is held, and one key for each order
that was handed out.

```csharp
foreach (Order order in Mapper<Order>.Stream(new ExportSource().Items(lines)))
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

## An input of your own

`Mapper<T>` reads from what it is handed. An **input** is a value that says "this
data, read this way": `Json.From(text)`, `Json.File(path)`, `Csv.File(path)` and
`source.Items(lines)` are inputs. A source describes the values of one item;
an input is a whole read, and it is the form in which a format of your own
meets `Mapper<T>`.

An input is a type that implements `IInput`, five members, one for each way
`Mapper<T>` asks for objects:

```csharp
public interface IInput
{
    T Map<T>();
    List<T> MapAll<T>();
    IEnumerable<T> Stream<T>();
    Task<List<T>> MapAllAsync<T>(CancellationToken cancellationToken);
    IAsyncEnumerable<T> StreamAsync<T>(CancellationToken cancellationToken);
}
```

`Mapper<T>.Map(input)` calls `input.Map<T>()`, and `MapAll`, `Stream`,
`MapAllAsync` and `StreamAsync` call the member of the same name. An input
usually opens its data, reads it into something `Mapper<T>` already reads (a
sequence of dictionaries, a reader, your own source's items) and hands that to
`Mapper<T>`. This one reads a text file of records, one on each line, written
as `Id=7;Name=Ada`:

```csharp
public readonly struct RecordsFile(string path) : IInput
{
    T IInput.Map<T>() => Mapper<T>.Map(Records().FirstOrDefault());

    List<T> IInput.MapAll<T>() => Mapper<T>.MapAll(Records());

    IEnumerable<T> IInput.Stream<T>() => Mapper<T>.Stream(Records());

    Task<List<T>> IInput.MapAllAsync<T>(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Mapper<T>.MapAll(Records()));
    }

    IAsyncEnumerable<T> IInput.StreamAsync<T>(CancellationToken cancellationToken) => Mapper<T>.StreamAsync(Records(), cancellationToken);

    // An iterator: the file is opened when the first record is asked for, and closed when the enumeration ends or is left.
    private IEnumerable<Dictionary<string, object?>> Records()
    {
        foreach (string line in File.ReadLines(path))
        {
            yield return line.Split(';')
                .Select(field => field.Split(['='], 2))
                .ToDictionary(pair => pair[0], pair => (object?)pair[1]);
        }
    }
}

public static class Records
{
    public static RecordsFile File(string path) => new(path);
}

List<Person> people = Mapper<Person>.MapAll(Records.File("people.txt"));
foreach (Person person in Mapper<Person>.Stream(Records.File("people.txt"))) { }
```

Four rules make an input behave like the ones of the library:

- **An input opens what it reads and closes what it opened**, also when the
  read fails or the enumeration is left. A reader, a stream or a sequence that
  the caller handed in stays the caller's.
- **`Stream` and `StreamAsync` open at the first `MoveNext`**, not when they
  are called, so an input that is made and never enumerated has opened nothing.
  An iterator method does that by itself; a call such as `File.ReadLines(path)`
  does not (it opens the file at once), so it is called inside one, as above.
- **The asynchronous members do not block on what can be awaited.** An input
  over a stream awaits its reads, header included. The input above has no
  asynchronous read to call, so its asynchronous members run the synchronous
  ones.
- **A struct input is not boxed.** `Mapper<T>` calls its members through a
  method compiled for its own type, so a `readonly struct` costs no allocation
  of its own. `IInput` is best implemented explicitly, as above, so that the
  type has no second way to map beside `Mapper<T>`.

`Mapper<T>.Map(input, target)` is refused: an input is read into new objects.

## Writing items to a target

A source that lists its `Names` can also be written from: each item goes to a
[target](targets.md), value by value, in the source's order and under its own
names.

```csharp
NamedLineSource people = new(new Field("Id", 0, 4), new Field("Name", 4, 12), new Field("Born", 16, 10), new Field("Score", 26, 8));
JsonTarget json = new();

Mapper.Write(people.Item("42  Ada         1815-12-10123.5   "), json.To(writer));   // {"Id":"42","Name":"Ada","Born":"1815-12-10","Score":"123.5"}
Mapper.WriteAll(people.Items(lines), json.To(writer));                                 // an array of such objects
Action<string, Utf8JsonWriter> write = people.For(json);                               // for a loop of one's own
```

`Mapper.Write` and `Mapper.WriteAll` take the item (or items) first, wrapped
by the source, then the output the target makes for a writer. `For` takes the
target and gives the method for an item and a writer. The method is made for each target on first use and kept in the source
instance. A source without `Names` cannot be written, since its values are not
known before an item is read: `For` says so and names the source by its
`Description`. A failing read is reported through `Failed`, with "could not be
written as" and the name in place of the member.

A source that overrides [`IsNull`](#items-that-are-not-objects) is asked of each item
that is written, as of each that is read: a null item is written as the target's null
put for an element, as a null reference is.

An item of a source that is registered is written as any other:
`Mapper.Write(item, json.To(writer))`. [Writing to targets of your own](targets.md) has
the rules.

## Sources read through a reader

A `Source<TItem>` is asked for the values of an item by name, in any order, as
often as it likes. Some formats cannot give that: the members of a JSON object
arrive in the order the text has them, can be read once, and the reader that
reads them (`Utf8JsonReader`) is a ref struct, which cannot be the item of a
`Source<TItem>` since a ref struct cannot be a type argument on every runtime
the library runs on. For such a format derive from `ReaderSource`. It is the
same engine: what an object is built from, the constructor, declared defaults,
init-only members, `[SourceName]`, the failures and the way they are worded are
all as for a `Source<TItem>`. What differs is how the values are met: the
compiled method first reads the members that arrive, each into a local, and
then builds the object.

You say what the reader can do, in delegates of your own types. The first is
the shape of a read, a generic delegate type with one type parameter, that you
give to the constructor; the reader is taken from it, and it is always passed
by reference, so it may be a ref struct, a struct or a class. Every registration
takes a `Delegate`, for the same reason that the type is yours, and checks its
shape when it is made: an `ArgumentException` says which shape was wanted and
which was given.

```csharp
public abstract class ReaderSource
{
    protected ReaderSource(Type read);                        // typeof(WordsRead<>)

    protected void Value(Delegate read);                      // a read of one type
    protected void Value(Func<Type, Delegate?> open);         // a read of a type asked for (every enum)
    protected void Null(Delegate isNull);                     // bool (ref TReader)
    protected void Skip(Delegate skip);                       // void (ref TReader)
    protected void Members(Delegate begin, Delegate next);    // string? (ref TReader); int (ref TReader, TNames, int)
    protected void Items(Delegate begin, Delegate next);      // string? (ref TReader); bool (ref TReader)
    protected void Entries(Delegate begin, Delegate next);    // string? (ref TReader); string? (ref TReader)

    protected abstract object Lookup(IReadOnlyList<string> names);

    public TRead For<TRead>() where TRead : Delegate;
    public bool TryFor<TRead>(out TRead? read) where TRead : Delegate;
}
```

A complete small example: a reader over words, `{ Id 5 Name Ann Tags [ x y ] }`.
It is compiled and run by the tests.

```csharp
public sealed class Ticket
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public string[]? Tags { get; set; }
}

// The reader: words separated by spaces, { } around an object, [ ] around a list. A ref struct, as
// a reader over spans is; it is passed by reference and never boxed.
public ref struct Words
{
    private readonly string[] _words;
    private int _at;

    public Words(string text) => _words = text.Split(' ');

    public readonly string Current => _words[_at];

    public void Skip()
    {
        int depth = 0;

        do
        {
            depth += Current is "{" or "[" ? 1 : Current is "}" or "]" ? -1 : 0;

            if (depth > 0)
            {
                _at++;
            }
        }
        while (depth > 0);
    }

    public int NextMember(Names names)
    {
        while (true)
        {
            _at++;

            if (Current == "}")
            {
                return -1;
            }

            string key = Current;
            _at++;

            if (names.Find(key) is >= 0 and int place)
            {
                return place;
            }

            Skip();
        }
    }

    public bool NextItem() => _words[++_at] != "]";

    public string? NextEntry() => _words[++_at] == "}" ? null : _words[_at++];
}

// What the lookup hands to NextMember: the names that are wanted, and where each is.
public sealed class Names(IReadOnlyList<string> names)
{
    private readonly List<string> _names = [.. names];

    public int Find(string name) => _names.IndexOf(name);
}

// The delegate types of the source: a read is generic, the others are not.
public delegate T WordsRead<T>(ref Words reader);

public delegate bool WordsIsNull(ref Words reader);

public delegate void WordsSkip(ref Words reader);

public delegate string? WordsBegin(ref Words reader);

public delegate int WordsNextMember(ref Words reader, Names names, int previous);

public delegate bool WordsNextItem(ref Words reader);

public delegate string? WordsNextEntry(ref Words reader);

public sealed class WordsSource : ReaderSource
{
    public WordsSource()
        : base(typeof(WordsRead<>))
    {
        Value(new WordsRead<int>(static (ref Words reader) => int.Parse(reader.Current)));
        Value(new WordsRead<string>(static (ref Words reader) => reader.Current));
        Null(new WordsIsNull(static (ref Words reader) => reader.Current == "null"));
        Skip(new WordsSkip(static (ref Words reader) => reader.Skip()));

        Members(
            new WordsBegin(static (ref Words reader) => reader.Current == "{" ? null : $"An object is wanted, and this is '{reader.Current}'."),
            new WordsNextMember(static (ref Words reader, Names names, int previous) => reader.NextMember(names)));
        Items(
            new WordsBegin(static (ref Words reader) => reader.Current == "[" ? null : $"A list is wanted, and this is '{reader.Current}'."),
            new WordsNextItem(static (ref Words reader) => reader.NextItem()));
        Entries(
            new WordsBegin(static (ref Words reader) => reader.Current == "{" ? null : $"An object is wanted, and this is '{reader.Current}'."),
            new WordsNextEntry(static (ref Words reader) => reader.NextEntry()));
    }

    protected override object Lookup(IReadOnlyList<string> names) => new Names(names);
}
```

Reading with it:

```csharp
WordsSource source = new();
WordsRead<Ticket> read = source.For<WordsRead<Ticket>>();

Words words = new("{ Id 5 Extra { a [ 1 2 ] } Name Ann Tags [ x y ] }");
Ticket ticket = read(ref words);      // Id 5, Name "Ann", Tags x and y; Extra is passed over
```

### Where the reader stands

This is the contract a reader source implements; the engine relies on it.

- A read (`Value`), `Null`, `Skip` and every `begin` are called with the
  reader on the first token of a value. A null is a value of one token: the
  engine does not pass over it, and the reader is on the last token of it as
  it stands.
- A read and `Skip` return with the reader on the last token of that value; for
  a value of one token, the same token.
- A `begin` returns null when the value is what is wanted (an object for
  `Members` and `Entries`, a list for `Items`) and leaves the reader where it is.
  Otherwise it returns the text that says why not ("An object is wanted, and this
  is a number."). The engine reports it as `NotAnObject` is reported for a
  `Source<TItem>`: for a member as "Property 'customer' could not be read into
  Order.Customer (Customer): An object is wanted, and this is a number.", for the
  root as "Order could not be read: An object is wanted, and this is a number.".
- The `next` of `Members` moves on from where the reader is (the first token of
  the object, or the last token of the value of the member before) to the next
  member that the lookup has a name for, passing over those it has not. It returns
  the place of that name in the list `Lookup` was given, with the reader on the
  first token of the member's value; or -1 with the reader on the last token of the
  object. `previous` is what it returned last for this object, -1 at first: a
  source can use it to guess the next name.
- The `next` of `Items` moves on from where the reader is (the first token of the
  list, where `begin` left it, or the last token of the element before) and returns
  true with the reader on the first token of the next element, false with the reader
  on the last token of the list. It is called again only after the element has been
  read, so a list that is empty is a first call that gives false.
- The `next` of `Entries` moves on from where the reader is (the first token of the
  object, or the last token of the value of the entry before) and returns the key of
  the next entry with the reader on the first token of its value, or null with the
  reader on the last token of the object.

`Lookup` is asked once for each object type when its method is compiled, with the
names of the members the plan reads, each once, in an order of its own. What it
returns is handed to `next` of `Members` for every object of that type, and must
be of the class that parameter has. Only members the plan reads have a name in it:
a member the source leaves out (`Includes`, `NamesOf`) or that nothing asks for is
passed over by `next`.

### What is built

For each target type one method is compiled and bound to your delegate type:
`For<WordsRead<Ticket>>()` is the method that reads a `Ticket`. It is kept in the
instance, and safe to use from many threads.

- **A single value.** A type the source has a `Value` read for (the exact type,
  then an open read) is read as one value wherever it is met: as the target, as
  a member, as an element or as the value of an entry. A `Nullable<T>` of such a
  type is read with the read of `T`.
- **An object.** The loop that reads the members that arrive, then the body that
  constructs it and assigns its members. A null is a missing value for every member:
  the member is left as the constructor made it, or gets the default a constructor
  parameter declares. A member that arrives twice under the same name is read again
  and the last one wins, except that a null never replaces a value. A member with
  more than one name (the aliases of `[SourceName]`, or what `NamesOf` gives) takes
  the best name, whichever arrives first: a worse name that arrives after a better
  one is passed over with `Skip`, which a member with a single name never needs. A
  name that two members ask for is read once and given to both, when they want the
  same type read in the same way; otherwise the source cannot build the type.
- **Lists.** `T[]`, `List<T>`, `HashSet<T>` and the interfaces the engine builds
  from them are read from `Items`.
- **Dictionaries.** `Dictionary<string, T>`, `IDictionary<string, T>` and
  `IReadOnlyDictionary<string, T>` are read from `Entries`; of two equal keys the
  last one wins. A dictionary with another kind of key is not built.
- **Nested objects, elements and entry values** that are objects or collections are
  methods of their own, so types that refer to each other, or to themselves, work.
- **A null** at the start of a target is `default` where the target's type has a
  null (a class, a `Nullable<T>`): it is the same for an element and the value of
  an entry. Where the type has none, the value is read as any other and the read says
  what is wrong with it: a list of `int` with a null in it fails at that element.
  `Null` is needed for every target.

### Failures

A failure is reported as for a `Source<TItem>`: `Failed(error, what)` with `what`
the value in words (`Describe(name)`, "Property 'id'" by default, where the name is
the first name `NamesOf` gave the member), what it was read into, and the reason:
"Property 'Id' could not be read into Order.Id (Int32)". An element of a list that
cannot be read is named by its place and an entry by its key, with the same words
as for a `Source<TItem>`: "The element at index 1 could not be read as Int32: ...",
"The entry 'b' could not be read as Int32: ...". A failure of the reader inside
an object, such as text that is not well formed, is reported for that object:
"Order could not be read: ...". The root of a list or a dictionary is named the
same way ("List<Int32> could not be read: The element at index 1 could not be read
as Int32: ..."), and the root of a single value is "The value could not be read into
Int32: ...", where "The value" is what `Describe` gives for an empty name. These
wordings are part of what a source can rely on. A failure of the reader inside an
element or an entry is reported with the place of it as the rest of the text of that
failure. Override `Failed` to throw what your format throws; it is handed the failure
as the engine words it, with the exception that was thrown inside it as the inner
exception.

### Targets that cannot be read

`TryFor` is false, and `For` throws an `InvalidOperationException` that says
what is missing, where the target, or something inside it, needs something the
source did not register (`Items` and a list is wanted, `Skip` and a member has two
names), a read it has not (a `Guid`, with no `Value` for it), or a shape this kind of
source does not build: an abstract class, a dictionary whose keys are not text, a
collection that is not a list, array, set or dictionary. A source that was written
wrongly (a `Lookup` that returns the wrong class, an open read that gives a delegate
of another type) throws an `InvalidOperationException` from both: it is not a target
that cannot be read, and `TryFor` does not answer false for it.

### Limits

- A reader source reads and does not write, fill an existing object or fold items.
- The reader is passed by reference to every call, and is never copied, boxed or kept.
  A reader that has to live across an `await` is not a reader source's to hold.
- `Includes`, `NamesOf`, `Describe` and `Failed` are asked as they are for a
  `Source<TItem>`: when a method is compiled, and for a failure.
- A read is called directly where its delegate is a `static` method or a method of an
  object, as for a `Source<TItem>`; any other is called through `Invoke`.

## What it costs

- **A value is read by a direct call** where the delegate is a `static`
  method, or a method of an object (also an extension method closed over its
  first argument, and a virtual method, which is called virtually). Any other
  delegate is called through `Invoke`: a multicast delegate, one from
  `Expression.Compile`, one on a struct. Both are fast; the direct call can
  be inlined.
- **Nothing is looked up for each value.** Delegates, arguments and the
  nested methods are constants of the compiled method.
- **`Mapper<T>.Map` of an item looks the compiled method up** in a dictionary on each call.
  `For<T>()` once, and then the delegate, is what a loop wants. The cache
  does not lock.
- **Compiling takes a lock** in the instance, once for each target type, and
  is safe from many threads.

## Limits

- A source reads exactly `TItem`: not classes derived from it.
- A pair with a registered source cannot be a query projection.
- A struct sequence's `Count` only sizes the collection, and only up to about a
  million elements before anything is read: a count that is wrong, or too large to
  believe, costs a copy and not a wrong result. It is read before the enumerator
  is taken.
- An exception from the enumerator's `Dispose` replaces what the read was doing
  (as a `foreach` does): it is not named by an element or an entry.
- Rule 6 builds a `Dictionary<TKey, V>` and nothing else: a `SortedDictionary`,
  a `ConcurrentDictionary`, an immutable dictionary, and a `TKey` that differs from
  the key of the source's entries are left to the rules after it.
- Used through its instance, a source that is not registered has no say about
  what an item of an enumerable `TItem` is: such an item read as the value
  itself is a plain list to the engine, which converts it as it converts any
  list. Registered, it is one item.
- A source's values are found when a method is compiled; a value that appears
  later in the items is not seen.

[Back to the README](../README.md)
