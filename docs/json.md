# JSON

The library reads and writes JSON on top of System.Text.Json. Reading is a
[source](sources.md) and writing is a [target](targets.md), written with the
same public API that is open to you: nothing in them uses what a caller of the
library cannot use. So everything the other documents say holds here: names
are matched by member name, values are converted to the types the members
have, a nested object is a nested method, and a failure says which property
and which member.

JSON is data you hand to [`Mapper<T>`](mapper.md), and a place you hand to
`Mapper`. There are three types in the namespace `IsomerAce.Json`:

- **`JsonSource`** reads JSON text, bytes and streams, and a `JsonElement`, into
  objects.
- **`JsonTarget`** writes objects, dictionaries, rows, tables and readers to a
  `Utf8JsonWriter`.
- **`Json`** says where JSON comes from and where it goes, over
  `JsonSource.Default` and `JsonTarget.Default` or the ones you give it:
  `Json.From(...)` and `Json.File(path)` are inputs for `Mapper<T>`, and `Json.ToText()`,
  `Json.ToUtf8()` and `Json.To(...)` are outputs for `Mapper.Write` and
  `Mapper.WriteAll`. It maps and writes nothing itself.

The examples here use these classes:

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
```

```csharp
using IsomerAce.Json;

Order? order = Mapper<Order>.Map(Json.From(text));       // from JSON text
string json = Mapper.Write(order, Json.ToText());        // to JSON text
```

## Reading

`Json.From(text)`, `Json.From(utf8)` (a `byte[]` or a `ReadOnlyMemory<byte>`),
`Json.From(stream)` and `Json.File(path)` are inputs: the JSON, read by
`JsonSource.Default`. `Json.From(x, source)` and `Json.File(path, source)` read
it with a `JsonSource` of your own. `Mapper<T>` reads them:

| | |
|---|---|
| `Mapper<T>.Map(Json.From(x))` | One JSON document, as a `T`. |
| `Mapper<T>.MapAll(Json.From(x))` | The elements of a JSON array, as a `List<T>`. |
| `Mapper<T>.Stream(Json.From(stream))`, `Mapper<T>.Stream(Json.File(path))` | The elements of a JSON array, one at a time as the stream or the file is read. |
| `Mapper<T>.StreamAsync(Json.From(stream), cancellationToken)` | The same without blocking, as an `IAsyncEnumerable<T>`. |
| `Mapper<T>.MapAllAsync(Json.From(stream), cancellationToken)` | The elements as a `List<T>`, without blocking. |

A span cannot be handed to a generic method, so it has the one door of its own,
on the source: `JsonSource.Default.Read<T>(utf8Span)` and
`ReadAll<T>(utf8Span)`. Everything else goes through `Mapper<T>`.

`T` is a class, a record, a struct, a single value, or a list or array of
those. Bytes may start with a byte order mark.

```csharp
string text = """{"id":7,"customer":"Ada","address":{"city":"London","street":"Main St"},"total":25.5,"placed":"2026-03-01T10:00:00Z","lines":[{"product":"Anvil","quantity":2},{"product":"Rope","quantity":1}]}""";

Order? order = Mapper<Order>.Map(Json.From(text));   // Id 7, Customer "Ada", Address.City "London", Total 25.5, two Lines
Order? fromBytes = Mapper<Order>.Map(Json.From(utf8));
Order? fromStream = Mapper<Order>.Map(Json.From(stream));
Order? fromFile = Mapper<Order>.Map(Json.File("order.json"));

int five = Mapper<int>.Map(Json.From("5"));
List<Order>? orders = Mapper<List<Order>>.Map(Json.From("[ ... ]"));
List<int> numbers = JsonSource.Default.ReadAll<int>("[1,2,3]"u8);   // 1, 2, 3
Order? nothing = Mapper<Order>.Map(Json.From("null"));            // null
```

A document that is JSON null gives `default`. A text or a stream that is null
is an `ArgumentNullException`; text that is not JSON is the `JsonException`
that System.Text.Json gives. No read closes a stream. A file named with
`Json.File` is opened by each read and closed when the read is done, also when
it fails; `Stream` and `StreamAsync` open it when the first element is asked for
and close it when the loop ends or is left. A file that is not there is a
`FileNotFoundException` when the input is read.

### How reading works

Text, bytes and streams are read forward, straight from a `Utf8JsonReader`,
and no `JsonDocument` is made of them. `JsonSource` does it with a
[reader source](sources.md#sources-read-through-a-reader) that it makes for
itself, written on the same public API that is open to you: the compiled
method for a type reads each member of an object as the reader meets it, into a
local, passes over the members the type does not have, and builds the object
when the object is over. So members may come in any order, and a type is read
in one pass over the text.

- **Bytes are read where they are.** A string is turned into UTF-8 in a buffer
  of the array pool, and a stream that is read as one value is read to its end
  into one. Neither is kept.
- **A stream read one element at a time** (`Stream`, `StreamAsync`) keeps a
  buffer of the pool, makes sure that a whole element is in it, reads exactly
  that element and drops its bytes. No document is made for an element.
- **A name is found by guessing the one that followed the last name.** What
  came after a name the last time is compared first, and a text that keeps its
  order (which is every text that is written by a program) finds each name
  with one comparison. Any other name is found by its bytes, and a name that
  is written with escapes (`"\u0069d"`) is the name it spells.
- **What is read is the same for both.** The names a member is found under,
  the values each type is read from, the types that are read, and the words of
  a failure are those of the rest of this page, whichever way the JSON came.
  One difference remains, and is [listed](#reading-text-and-reading-a-parsed-element).
- **A parsed `JsonElement` is read from the document it is in:**
  `Map`, `MapAll` and `Mapper<T>.Map(element)`.
- **A type the reader cannot build is read from a parsed document:** a type in
  which two members are read from one JSON name (`X` and a member with
  `[JsonPropertyName("x")]`). A type that cannot be built either way is an
  `InvalidOperationException`.
- **The limits of the reader are the defaults of `Utf8JsonReader`:** depth 64, no
  comments, no trailing commas.

### Names

A member is read from the property with its name, exactly as written, and
otherwise from the property with the name the naming policy gives it. For
`JsonSource.Default` that is camel case: `FirstName` is
read from `FirstName`, else from `firstName`. Where a member has
`[SourceName("nick")]`, those names come first. The first property that is
found and is not JSON null is the value.

```csharp
public sealed class Customer
{
    public string? FirstName { get; set; }

    [SourceName("nick")]
    public string? Alias { get; set; }
}

Mapper<Customer>.Map(Json.From("""{"FirstName":"Exact","firstName":"Camel"}"""));    // FirstName "Exact"
Mapper<Customer>.Map(Json.From("""{"firstName":"Camel"}"""));                        // FirstName "Camel"
Mapper<Customer>.Map(Json.From("""{"nick":"Countess"}"""));                          // Alias "Countess"

Mapper<Customer>.Map(Json.From("""{"first_name":"Snake"}""", new JsonSource(JsonNamingPolicy.SnakeCaseLower)));   // FirstName "Snake"
Mapper<Customer>.Map(Json.From("""{"firstName":"Camel","FirstName":"Own"}""", new JsonSource(null)));             // FirstName "Own"
```

`new JsonSource(naming)` takes any `JsonNamingPolicy`; `null` reads the
member's own name only. Make one source and keep it: it holds the methods it
compiled, one for each type, made on first use.

### Attributes of System.Text.Json

Two are honoured, both ways, on properties, fields and the properties that
constructor parameters stand for (`[property: JsonPropertyName("x")]` on a
record's parameter):

- **`[JsonPropertyName("full_name")]`** is the member's name in the JSON, exactly
  as given: no naming policy changes it, on reading or writing. On reading
  it is the only name tried first, and the member's own name is not tried
  at all; the names of `[SourceName]` follow it. A failure names the property
  as the attribute gives it.
- **`[JsonIgnore]`** leaves the member out, on reading and on writing, with no
  condition or with `Always`. `Never` leaves nothing out. `WhenWriting`
  (where System.Text.Json has it) leaves the member out of the text and reads
  it; `WhenReading` writes it and does not read it. `WhenWritingNull` and
  `WhenWritingDefault` are read as `Never`: the target decides by the kind of a
  member, not by its value, so the member is read and is always written
  (`omitNulls` is the target's own way of leaving nulls out).

```csharp
public sealed class Person
{
    [JsonPropertyName("first_name")]
    public string? First { get; set; }

    [JsonIgnore]
    public string? Secret { get; set; }
}

Mapper<Person>.Map(Json.From("""{"first_name":"Ada","Secret":"x"}"""));   // First "Ada", Secret null
Mapper.Write(new Person { First = "Ada", Secret = "x" }, Json.ToText());   // {"first_name":"Ada"}
```

No other attribute is honoured: not `[JsonPropertyOrder]`, `[JsonInclude]`,
`[JsonConstructor]`, `[JsonConverter]`, `[JsonStringEnumMemberName]`,
`[JsonExtensionData]` or `[JsonNumberHandling]`.

A property that is absent or JSON null is a missing value: the member stays
as the constructor made it. A missing constructor argument gets the default
value its parameter declares, and the type's default where it declares none.

### Types

A value is read as the type the member has, from the JSON kind that belongs
to it:

- `bool`, from `true` or `false`.
- `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`,
  `double`, `decimal`, from a JSON number. `IntPtr`, `UIntPtr` and
  `BigInteger` are read from a number too, and on .NET 8 and later `Half`,
  `Int128` and `UInt128`. A number out of the range of the type, or with a
  fraction for a whole-number type, is a failure; a `float`
  or `double` out of its range is an infinity on .NET 8 and later, and a failure on .NET Framework. A `float` or `double` is the nearest
  one to the digits, where `JsonSerializer` reads some long numbers one step beside it.
- `string`, from a JSON string; `char`, from a string of one character.
- `Guid`, `DateTime` and `DateTimeOffset`, from a string in ISO 8601.
  `TimeSpan` from `[-][d.]hh:mm:ss[.fffffff]`, with no white space around it.
  On .NET 8 and later `DateOnly` from `yyyy-MM-dd` and `TimeOnly` from
  `HH:mm:ss[.fffffff]`, where the seconds may be left out and a number may be
  written with one digit (`12:34`, `1:2:3`), as `JsonSerializer` reads them.
- `byte[]`, from a string in base64.
- `Uri` (absolute or relative), `Version`, `IPAddress` and `Rune` (one
  character), from a string; and a class derived from `Uri` or `IPAddress`, by its own
  `Parse` or its constructor that takes the text. One derived from `Uri` that has a public
  parameterless constructor is read from a JSON object as well, as any class.
- An array, a `List<T>`, a `HashSet<T>` or an interface they implement, from
  a JSON array. `T` is any of these types or an object. A JSON null element is
  null where `T` has a null (a class, a string, a nullable, a list), and a
  failure where it has none (a number, a struct).
- An object (class, record, struct), from a JSON object, which is mapped by
  the source's own method: nested objects to any depth, and a type that
  contains itself (a tree). A value of another kind (`{"address":5}`) is a
  failure, not an object with nothing in it.
- An enum and a `Dictionary<K, V>`, as below; a `JsonElement` and an
  `object`, as below that.

A `Nullable<T>` member is read as `T`. A JSON string is never read as a
number, and a number is never read as a string: `{"total":"25.5"}` is a
failure for a `decimal` member, as is `{"customer":5}` for a `string`.

Public properties and public fields are members; init-only properties and
constructor arguments are set as for any other source.

### Enums

A JSON number is the enum's number. A JSON string is the name of one of its
members, in any case, and for flags a list of names: `"read, WRITE"`. A string
that holds a number (`"3"`) is refused, and so is a name the enum does not
have.

```csharp
public enum Status { New = 1, Paid = 2, Shipped = 3 }

[Flags]
public enum Rights { None = 0, Read = 1, Write = 2 }

public sealed class Ticket
{
    public int Id { get; set; }
    public Status Status { get; set; }
    public Rights Rights { get; set; }
}

Mapper<Ticket>.Map(Json.From("""{"id":1,"status":"paid","rights":"read, WRITE"}"""));   // Paid, Read | Write
Mapper<Ticket>.Map(Json.From("""{"id":2,"status":3,"rights":3}"""));                     // Shipped, Read | Write
Mapper<Ticket>.Map(Json.From("""{"status":"3"}"""));                                     // DataException
Mapper<Ticket>.Map(Json.From("""{"status":"Lost"}"""));                                  // DataException
```

A number that fits the enum's type but is not one of its members is
accepted, as `Enum` itself does: `{"status":9}` is `(Status)9`.

### Dictionaries

A `Dictionary<K, V>` member (also as `IDictionary<K, V>` or
`IReadOnlyDictionary<K, V>`) is written and read back into the same entries. With
`string` keys it is read from a JSON object: each property is
an entry, under its name as it is, whatever the naming policy. `V` is read by
the rules above, so it may be a number, a string, an enum, an object, a list,
a dictionary again, a `JsonElement` or an `object`. A JSON null entry is null
where `V` has a null (a class, a string, a nullable), is a `JsonElement` of kind
`Null` for a `JsonElement`, and is a failure that names the entry where `V` has
none (`Dictionary<string, int>`), as a null element of a `List<int>` is. Where a
key comes twice, the last one is kept.

Keys that have a text are property names too, as `JsonSerializer` writes them where
it takes such a key (on .NET Framework it writes more digits of a `double`, and on .NET 8
for an `Int128` or a `UInt128` a text that is no number): every
number (`BigInteger`, `nint`, `Half` and `Int128` too), `bool`, `char`, `Guid`, an enum (its name),
`DateTime`, `DateTimeOffset`, `TimeSpan`, `DateOnly`, `TimeOnly`, `Uri`, `Version`,
`IPAddress` and `Rune`. A key that is none names itself in the error: `The key 'x'
could not be read as Int32`. Any other key (a record, a tuple) is in an array of
`{"Key":...,"Value":...}`, and is read back by the rules for its type. An array of that form
is read for keys that have a text too.

What you say about the type holds for a key: a conversion to text that you register with
`Mapper.AddConversion` gives the name, and one from text reads it. With one to something
else than text, or in a target of your own that has a put for the type, the entries are in the
array, each key written as that says. A `Uri` and a `Version` are always their text.

```csharp
Mapper.Write(new Dictionary<int, string> { [1] = "a" }, Json.ToText());               // {"1":"a"}
Mapper<Dictionary<int, string>>.Map(Json.From("""{"1":"a"}"""));                       // the same entries
Mapper.Write(new Dictionary<(int, int), string> { [(1, 2)] = "a" }, Json.ToText());   // [{"Key":{"Item1":1,"Item2":2},"Value":"a"}]
```

A key of type `object` or `byte[]` is written so, and does not equal the key that is
read back: that is a `JsonElement`, or another array.

Only a `Dictionary<K, V>` and the two interfaces above are built: a
`SortedDictionary`, a `ConcurrentDictionary`, a `Hashtable`, a non-generic
`IDictionary` and the immutable collections are not read, and fail with
`InvalidOperationException` ("X has no usable source"), as any type the engine
has no rule for does.

```csharp
public sealed class Basket
{
    public Dictionary<string, int> Counts { get; set; } = [];
    public Dictionary<string, Line> Lines { get; set; } = [];
}

Basket? basket = Mapper<Basket>.Map(Json.From("""{"counts":{"Apples":3,"Pears":4},"lines":{"a":{"product":"Anvil","quantity":2}}}"""));

// basket.Counts["Apples"] is 3, basket.Lines["a"].Product is "Anvil"
```

A dictionary is also read as the root: `Mapper<Dictionary<string, int>>.Map(Json.From("""{"Apples":3}"""))`.

### `JsonElement` and `object` members

A member of type `JsonElement` gets the property's element, and a member of
type `object` the same element as an object. Both are copies, so they stay
usable after the read is done with the JSON they came from. The same holds
for the elements of a `List<JsonElement>`, a `JsonElement[]` or a
`List<object>`, and for the values of a dictionary.

```csharp
public sealed class Envelope
{
    public int Number { get; set; }
    public JsonElement Payload { get; set; }
    public object? Extra { get; set; }
}

Envelope? envelope = Mapper<Envelope>.Map(Json.From("""{"number":1,"payload":{"city":"Rome","tags":["a","b"]},"extra":[1,2]}"""));

string? city = envelope.Payload.GetProperty("city").GetString();   // "Rome"
int tags = envelope.Payload.GetProperty("tags").GetArrayLength();   // 2
JsonElement extra = (JsonElement)envelope.Extra!;                  // an array of two numbers
```

`Mapper<JsonElement>.Map(Json.From(text))` and `MapAll` clone the same way,
and so does everything that holds elements: `IEnumerable<JsonElement>` (which
is a `List<JsonElement>`), `HashSet<JsonElement>`, `JsonElement?` and a list of it. A JSON null is `null` for an
`object`, and a `JsonElement` of kind `Null` for a `JsonElement` that is a member, an
element of a list or an entry of a dictionary. A root that is JSON null is the default
of the type, as for every type: `Mapper<JsonElement>.Map(Json.From("null"))` is `default`, an
element of kind `Undefined`. A nested object or
array that is mapped to a class or a list is not cloned: it is read into the objects,
and the document goes.

### Failures

A value that cannot be read as the member's type is a `DataException`, from
the source's ordinary failure path. Its message is the property, the member and
its type, and the reason; the exception that was thrown is the inner
exception:

```csharp
Mapper<Order>.Map(Json.From("""{"id":"seven"}"""));
// DataException: Property 'id' could not be read into Order.Id (Int32): The requested operation requires an element of type 'Number', but the target element has type 'String'.
```

The property is named as the naming policy gives the member's first name
(the alias, where there is one), whether the document spells it that way or
as the member is spelled: `{"Id":"x"}` read into an `Id` member says
`Property 'id'`. An element of a list and an entry of a dictionary that fail
say which one:

```
Property 'scores' could not be read into Result.Scores (List`1): The element at index 1 could not be read as Int32: <the reason>
Property 'counts' could not be read into Basket.Counts (Dictionary`2): The entry 'a' could not be read as Int32: <the reason>
```

An element that is an object names its own property and member, as a nested
object does. A value that is not an object where one is wanted is refused
with `A JSON object is wanted, and this is a JSON number.`, in a nested
object, as the root, as an element of a list or of `MapAll`, and where an
element is passed to `Map`. A member names itself (`Property 'address' could
not be read into Order.Address (Address): A JSON object is wanted, and this is
a JSON number.`), an element of a list its index, and a root the type
(`Order could not be read: A JSON object is wanted, and this is a JSON array.`).
A JSON array where an object is wanted is refused that way, and so is a value
that is no array where a list is wanted: `A JSON array is wanted, and this is a
JSON object.`

A root or an element of `MapAll` that is a single value, a list or a
dictionary says which one it was:

```
The JSON could not be read into Int32: <the reason>
Element 3 of the JSON array could not be read into Int32: <the reason>
```

### Reading text and reading a parsed element

Reading text, bytes and a stream, and reading a `JsonElement` that is parsed
already, give the same objects and the same failures. Text is read forward first,
which is the fast way; a read that fails for any reason other than the text not
being JSON is done again from a document made of the same bytes, and what that gives,
its result or its failure, is the answer. For a list of text or bytes the whole
list is read again; for the elements of a stream, only the element that failed.
Text that is not JSON is the `JsonException` of the reader.

A read that fails runs the code of the target a second time: a setter or a constructor
that throws is entered once by the forward read and once by the document. A read that
succeeds enters each once.

#### A stream sees one element at a time

`Stream` and `StreamAsync` over a stream read the elements as they come, so they can
say only what the element in hand says. When an element holds a value that cannot be
read and the text after it is not JSON (`[{"id":"x"},` or `[{"id":"x"}}]`), a stream
reports the element's `DataException`, where text and bytes, which are one document,
report the `JsonException` of the reader. A root that is not an array is an
`InvalidOperationException` from every entry; a stream words it "the document starts
with", text and bytes "the document holds". An element that fails ends the enumeration:
the elements already handed out keep their values and no more come.

#### A member that is in the text more than once

A member that is in one object more than once, with a JSON null among the repeats,
is read differently. Read forward, a null never replaces a value read earlier
(`{"id":1,"id":null}` gives 1); read from a parsed element, the last occurrence
decides and a null there means the member is missing.

### Streaming a large array

`Stream` and `StreamAsync` read the stream in blocks.
An element is read and handed out as soon as it is whole in the buffer, and
its bytes are dropped, so a file of any length is read in the memory of its
largest element.

```csharp
foreach (Order order in Mapper<Order>.Stream(Json.From(stream)))
{
    // one element at a time
}

await foreach (Order order in Mapper<Order>.StreamAsync(Json.From(stream), cancellationToken))
{
    // the same, without blocking a thread
}
```

- The method that maps is compiled when `Stream` is called, and the stream is
  not touched until the result is enumerated.
- A block may end anywhere: in a multi-byte character, an escape, a number,
  between a comma and the next value. A byte order mark at the start is skipped.
- An element that goes on over many blocks is scanned for its closing bracket
  as the bytes come and read once, when it can be whole, so a huge element
  costs no more than its size.
- A malformed element is a `JsonException` when it is reached: the elements
  before it have been handed out. A stream that ends before the array is
  closed is a `JsonException`, and so is anything but white space after the
  closing bracket.
- A document that is not an array is an `InvalidOperationException`: "MapAll
  and Stream read the elements of a JSON array, and the document starts with a
  JSON number. Use Map for a single value."
- The stream is not closed.

### JSON straight into a bulk insert

An element at a time is what a bulk insert wants:

```csharp
using FileStream file = File.OpenRead("products.json");   // [{"id":1,"name":"Anvil"},{"id":2,"name":"Rope"}]

long written = connection.BulkInsert("Product", Mapper<Product>.Stream(Json.From(file)));
```

The file is read as the insert asks for rows. See [CSV files and bulk
insert](csv.md) for the insert itself.

## Writing

`Json.ToText()`, `Json.ToUtf8()` and `Json.To(...)` are outputs: where the JSON
goes, and what the call gives back. `Mapper.Write` writes one item to one,
`Mapper.WriteAll` a list, a table or a reader as an array, and
`Mapper.WriteAllAsync` does it without blocking:

| Output | The call gives back |
|---|---|
| `Json.ToText()` | The JSON as a `string`. |
| `Json.ToUtf8()` | The JSON as a new `byte[]`. |
| `Json.To(Stream)` | The number of items written; the stream is not closed. |
| `Json.To(IBufferWriter<byte>)` | The number of items written. |
| `jsonTarget.To(Utf8JsonWriter)` | The number of items written, to a writer of your own. |

Each takes a `JsonTarget` as its last argument (`Json.ToText(target)`,
`Json.To(stream, target)`), and `JsonTarget.Default` where none is given.

| | |
|---|---|
| `Mapper.Write(item, output)` | One item. |
| `Mapper.WriteAll(items, output)` | A list, a table, a reader or a sequence, as an array. |
| `Mapper.WriteAllAsync(reader, output, cancellationToken)` | Every remaining row of a reader as an array, without blocking. |
| `Mapper.WriteAllAsync(asyncItems, output, cancellationToken)` | The items of an async sequence as an array. |
| `Mapper.WriteAllAsync(items, output, cancellationToken)` | A list, a table, its rows or a source's items as an array, sent on without blocking. |

```csharp
Order order = ...;   // Id 7, Customer "Ada", an address, a total of 25.5, two lines

string text = Mapper.Write(order, Json.ToText());
```

```
{"Id":7,"Customer":"Ada","Address":{"City":"London","Street":"Main St"},"Total":25.5,"Placed":null,"Lines":[{"Product":"Anvil","Quantity":2},{"Product":"Rope","Quantity":1}]}
```

```csharp
Mapper.WriteAll(orders, Json.ToText());                        // an array of such objects
Mapper.Write(5, Json.ToText());                                // 5
Mapper.Write(new List<string?> { "a", null }, Json.ToText());  // ["a",null]
```

What is written is whatever the engine can read values from: an object, a
record, a dictionary, a list, a single value, a `DataRow`, a
`DataTable`, a reader, a CSV file, or a source of your own that lists its
`Names`. [Writing to targets](targets.md) has the rules.

### `Default` and `Web`

`JsonTarget.Default` writes the names as they are. `JsonTarget.Web` writes them
in camel case, as `JsonSerializerDefaults.Web` does. An output made with no
target uses `Default`.

```csharp
Mapper.Write(order, Json.ToText(JsonTarget.Web));
```

```
{"id":7,"customer":"Ada","address":{"city":"London","street":"Main St"},"total":25.5,"placed":null,"lines":[{"product":"Anvil","quantity":2},{"product":"Rope","quantity":1}]}
```

### Options

`new JsonTarget(naming, enumNames, omitNulls, encoder, maxDepth)`:

- **`naming`** is a `JsonNamingPolicy` that changes every name; `null` leaves
  them as they are.
- **`enumNames`**: an enum is its number by default, as `JsonSerializer`
  writes it. With `true` it is its name, and a combination of flags a list of
  names. Every type that has a put of its own is written as before.
- **`omitNulls`**: a member that is null is left out. A null element of an
  array is still written.
- **`encoder`** escapes names and values. The default is
  `JavaScriptEncoder.Default`, which escapes `<`, `>` and every character
  outside basic Latin.
- **`maxDepth`** is how many objects, arrays and dictionaries may be inside
  one another in an item that is written, the item included. The default is
  1,000, which `JsonTarget.Default` and `JsonTarget.Web` have; a number below
  1 throws an `ArgumentOutOfRangeException`. What happens beyond it is under
  **Depth** [below](#the-same-text-as-jsonserializer).

```csharp
Ticket ticket = new() { Id = 1, Status = Status.Paid, Rights = Rights.Read | Rights.Write };

Mapper.Write(ticket, Json.ToText());                                        // {"Id":1,"Status":2,"Rights":3}
Mapper.Write(ticket, Json.ToText(new JsonTarget(null, enumNames: true)));  // {"Id":1,"Status":"Paid","Rights":"Read, Write"}
Mapper.Write(order, Json.ToText(new JsonTarget(JsonNamingPolicy.CamelCase, omitNulls: true)));   // no "placed"
Mapper.Write("a<b>ø", Json.ToText(new JsonTarget(null, encoder: JavaScriptEncoder.UnsafeRelaxedJsonEscaping)));   // "a<b>ø"
Mapper.Write("a<b>ø", Json.ToText());                                      // "a\u003Cb\u003E\u00F8"

JsonTarget deep = new(JsonNamingPolicy.CamelCase, maxDepth: 5_000);
string text = Mapper.Write(tree, Json.ToText(deep));                        // a tree of up to 5,000 levels
```

Make one target and keep it. It holds the methods it compiled, one for each
source type. `Json.ToText` and `Json.ToUtf8` give the output the target keeps,
so nothing is allocated for them. An output for a stream, a buffer or a writer is
one small object, made for each call; where a call is made over and over, make
the output once too: `Output<long> output = Json.To(stream, target);`.

### The same text as `JsonSerializer`

For the types below, and for objects, nested objects, lists, arrays,
dictionaries with string keys, nullables and enums made of them,
`Mapper.Write(x, Json.ToText())` is the text `JsonSerializer.Serialize(x)` gives
with default options, and `Mapper.Write(x, Json.ToText(JsonTarget.Web))` the text it gives with
`JsonSerializerDefaults.Web`. The tests hold the two together over many models, on each framework's
own System.Text.Json.

`bool`, `byte`, `sbyte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`,
`float`, `double`, `decimal`, `Guid`, `DateTime`, `DateTimeOffset`, `TimeSpan`
(as `[-][d.]hh:mm:ss[.fffffff]`), `byte[]` (base64), `char` (a string of one
character), `Uri` (as it was written), `Version`, `string`, `JsonElement` (as
it is), and on .NET 8 and later `DateOnly`, `TimeOnly`, `Half`, `Int128` and
`UInt128`. An enum is its number, or with `enumNames` what
`JsonStringEnumConverter` writes: its name, the names of a flags value joined
by `, `, and the number for a value that has no name. The keys of a
dictionary are written as they are, whatever the naming policy, and a null
entry of a dictionary is written as `null` whatever `omitNulls` says, as
`JsonSerializer` does. `[JsonPropertyName]` and `[JsonIgnore]` are honoured
([above](#attributes-of-systemtextjson)).

```csharp
Mapper.Write(order, Json.ToText()) == JsonSerializer.Serialize(order);                                               // true
Mapper.Write(order, Json.ToText(JsonTarget.Web)) == JsonSerializer.Serialize(order, new JsonSerializerOptions(JsonSerializerDefaults.Web));   // true
```

Where it ends:

- **An `IPAddress` and a `Rune` are their text** (`"10.0.0.1"`, `"x"`), where
  `JsonSerializer` fails for the first and writes the second as the object of its
  properties. A value of a class derived from `Uri` or `IPAddress` is the text
  of that type, and is read back through its constructor that takes the text. For a class
  without one, the error says to register a conversion. One derived from `Uri` that has a public
  parameterless constructor is an object of its properties.
- **`BigInteger`, `nint` and `nuint` are numbers**, with every digit, where
  `JsonSerializer` writes the first as the object of its properties and fails for the
  others. A dictionary with keys that `JsonSerializer` refuses is
  [an array of keys and values](#dictionaries), or an object where the key has a text
  (`BigInteger`, `nint`, `IPAddress`, `Rune`).
- **A conversion you register comes first**, both ways: with
  `AddConversion<IPAddress, string>` or `AddConversion<string, IPAddress>` an address is
  what the function gives. A `Uri` and a `Version` themselves are always their text.
- **A type of your own that formats itself is an object** of its properties, as
  `JsonSerializer` writes it, and is read back from one.
- **A `float` or `double` that is NaN or infinite** throws an
  `ArgumentException`, as the writer does.
- **Attributes of System.Text.Json other than `[JsonPropertyName]` and
  `[JsonIgnore]` are not read.** `[JsonPropertyOrder]`, `[JsonInclude]`,
  `[JsonStringEnumMemberName]` and converters change what `JsonSerializer`
  writes and do nothing here. `[JsonIgnore(Condition = WhenWritingNull)]` and
  `WhenWritingDefault` do not leave the member out: it is always written.
- **Public fields are written**, which `JsonSerializer` does only when told to.
- **The naming policy does not name dictionary keys**, as with
  `JsonSerializer`. A policy that gives two members one name writes that
  name twice: the writer does not check, and most readers keep only the last.
- **A key that is not valid text** (a lone surrogate) is written with U+FFFD in
  its place, as `JsonSerializer` writes it, with the target's encoder. An
  encoder that does not escape U+FFFD (`UnsafeRelaxedJsonEscaping`) writes the
  character itself, where `JsonSerializer` writes the escape `\uFFFD`.
- **An attribute is read from the property as its own class declares it.** One on
  a virtual property of a base class is not seen through an override that has
  none: `JsonSerializer` then writes both the override's name and the base
  property's name, which a target that gives a member one name cannot do.
- **A `Half` that is NaN or infinite** throws an `ArgumentException`, as a
  `float` does; `JsonSerializer` fails for it with another exception.
- **The options of a writer you make** are its own: with
  `Mapper.Write(item, target.To(utf8JsonWriter))` the names are encoded by the target's
  encoder and the values escaped by the writer's. The forms that make their own
  writer use the target's encoder for both.
- **No indentation, and no `JsonSerializerOptions`.** For indented output make
  a `Utf8JsonWriter` with `new JsonWriterOptions { Indented = true }` and call
  `Mapper.Write(item, JsonTarget.Default.To(writer))`.
- **Depth.** 1,000 objects, arrays and dictionaries inside one another are
  written, where `JsonSerializer` writes 64 unless told otherwise; a target
  made with `maxDepth` writes that many. The next level fails as it does for
  [every target](targets.md#limits), and so does a graph that contains itself:
  an `InvalidOperationException`, "The objects are nested too deep to write. A
  graph with a cycle cannot be written." That holds for every form that makes
  its own writer (`Json.ToText`, `Json.ToUtf8`, `Json.To(stream)`,
  `Json.To(bufferWriter)`), with `Write`, `WriteAll` and `WriteAllAsync`
  alike: an item of `WriteAll` may be as deep as an item of `Write`, since
  the array around the items is no level. `Utf8JsonWriter` has a limit of its
  own (`JsonWriterOptions.MaxDepth`, 1,000 unless it is set) and counts that
  array, so the writers the forms make are given one level more than the
  target's `maxDepth`, and the limit a caller meets is the target's. A
  `JsonElement` is the exception: it is a single value to the target, so the
  levels inside it are counted by the writer alone, which refuses the one
  beyond `maxDepth` + 1 with a message of its own. A writer
  you make and hand to `target.To(writer)` keeps the limit of its own options,
  whatever the target was given: it refuses the level beyond its `MaxDepth`
  with a message of its own, about its maximum depth. With the default options
  that is level 1,001, and the array of `WriteAll` is one of its levels, so an
  item of `WriteAll` that is 1,000 levels deep is refused. Give such a writer
  a `MaxDepth` above the target's `maxDepth` where the target's limit is the
  one that should hold. A level needs stack, and a higher limit does
  not give a thread more of it: where the stack is nearly full the write fails
  with the library's message, whatever the limit. Measured on Windows with a
  stack of 1 MB, objects inside one another 5,000 deep are written on .NET 8
  and .NET 10, and 2,000 deep on .NET Framework, which holds back half of the
  stack; a deeper tree wants a thread made with a larger stack.
- **A write that fails** (NaN, a value no put takes, a sequence that throws)
  sends nothing more: what the writer still held is dropped, and the failure
  that is thrown is the one that happened, also where the stream itself has
  failed by then. Bytes that a synchronous or asynchronous write has already
  sent stay in the stream.

### Forms

The forms write the same bytes:

```csharp
string text = Mapper.Write(order, Json.ToText());
byte[] utf8 = Mapper.Write(order, Json.ToUtf8());

Mapper.Write(order, Json.To(stream));           // the stream is left open, and what was in it stays

ArrayBufferWriter<byte> buffer = new();
Mapper.Write(order, Json.To(buffer));           // any IBufferWriter<byte>

using Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true });
Mapper.Write(order, JsonTarget.Default.To(writer));   // your own writer; flush or dispose it
```

`Json.ToText()` and `Json.ToUtf8()` keep a buffer for each thread, so a call does not allocate
a new one. A buffer that has grown past 1 MB is not kept.

A write to a stream or a buffer writer uses a pooled buffer of about 16 KB and
send completed buffers while the source is being read. They do not retain
the whole result. A single large token, such as a string, can require a
larger buffer; the memory needed depends on that token, not the total output.
This applies to objects, sequences, rows and custom sources alike. The stream
is flushed at the end and remains open. On failure pending bytes are discarded
without another write or flush. A caller-supplied `Utf8JsonWriter` still has
the caller's own buffering and flushing behavior.

### A query's reader straight to a response stream

`Mapper.WriteAllAsync` writes every remaining row of a reader as an array of
objects. Rows are read with `ReadAsync`, and what is written is sent to the
stream whenever it has grown to about 16 KB and at the end, so a large result
is written in bounded memory. The method that writes a row is looked up
once. An empty result is `[]`. Neither the reader nor the stream is closed.

```csharp
using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);   // select Id, Name, Price from Item order by Id

await Mapper.WriteAllAsync(reader, Json.To(response.Body, JsonTarget.Web), cancellationToken);
```

```
[{"id":1,"name":"Anvil","price":2.5},{"id":2,"name":null,"price":4},{"id":3,"name":"Rope","price":0.5}]
```

`Mapper.WriteAll(reader, Json.To(stream))` writes the same array with `Read()`, where
blocking is fine. Cancellation is honoured between rows: the token that is given
stops the writing with an `OperationCanceledException`, and what has been sent
stays in the stream.

### Objects from an unbuffered query

`Mapper.WriteAllAsync` takes any `IAsyncEnumerable<T>`, so the objects of
`QueryUnbufferedAsync` go to the stream as they come:

```csharp
await Mapper.WriteAllAsync(connection.QueryUnbufferedAsync<Product>("select Id, Name from Item order by Id"), Json.To(response.Body), cancellationToken);
```

```
[{"Id":1,"Name":"Anvil"},{"Id":2,"Name":null},{"Id":3,"Name":"Rope"}]
```

The method that writes an item is looked up with the first item, so a
sequence that is empty is `[]` whatever its type. An item type that cannot be
written fails the returned task before anything is written, where the type is
known from `T`; for `T` of `object` or an interface it fails on the first item.
It is a failed task, not an exception thrown by the call.

### Deriving a target

`JsonTarget` is not sealed. A class derived from it registers puts for the
types of its own in its constructor, as any [target](targets.md) does, and
keeps everything the base writes:

```csharp
public sealed class Money(decimal amount, string currency)
{
    public decimal Amount { get; } = amount;
    public string Currency { get; } = currency;
}

public sealed class Price
{
    public string? Name { get; set; }
    public Money? Cost { get; set; }
}

public sealed class MoneyTarget : JsonTarget
{
    public MoneyTarget()
    {
        Put<Money>(static (writer, name, value) => writer.WriteString(name, Text(value)));
        PutElement<Money>(static (writer, value) => writer.WriteStringValue(Text(value)));
    }

    private static string Text(Money money) => money.Amount.ToString("0.00", CultureInfo.InvariantCulture) + " " + money.Currency;
}

Mapper.Write(new Price { Name = "Anvil", Cost = new Money(12.5m, "NOK") }, Json.ToText(new MoneyTarget()));   // {"Name":"Anvil","Cost":"12.50 NOK"}
Mapper.Write(new Money(3m, "USD"), Json.ToText(new MoneyTarget()));                                          // "3.00 USD"
```

## Reading by default through `Mapper`

A `JsonElement` is read as JSON wherever the mapper meets one, with nothing
registered. Without that, it would be an ordinary object with the properties
`ValueKind` and so on, which is never what is meant.

```csharp
JsonElement element = JsonDocument.Parse(text).RootElement;

Order? order = Mapper<Order>.Map(element);
List<Order> orders = Mapper<Order>.MapAll(new List<JsonElement> { element, element });
```

A member of type `JsonElement` in an object that is mapped to a class is read
as an object member: mapping `new Envelope { Number = 3, Payload = element }`
to a class with `Address? Payload` gives the address that the element holds.

It is `JsonSource.Default` that does it, registered the first time a method is
compiled for a `JsonElement` and no source is registered for it. A source that
you register for `JsonElement` with `Mapper.AddSource`, before or after, wins:
see [registration](sources.md#registration). An application that never maps a
`JsonElement` never loads System.Text.Json because of this library.
[How it is built](internals.md#the-json-source-and-the-proof-project) says
where the one hook is.

## What it costs

- **Both ways compile a method once for each type**, on first use, and keep it.
  After that nothing is looked up for each value: puts, names, conversions and
  the methods of nested objects are constants of the compiled method. The
  first use of a type is slower than the next.
- **Writing is a `Utf8JsonWriter` driven by that method.** There is no
  converter lookup for each value and no reflection for each item; the names
  are encoded once. `JsonSerializer` does the same job with its own metadata
  and converters. 1,000 orders with an address and lines each took 281 µs
  here, 432 µs with `JsonSerializer` and 306 µs with its source generator, and
  nothing was allocated for the write.
- **Reading text, bytes and streams is a `Utf8JsonReader` driven by the
  compiled method.** No document is built and no member is looked up in an
  object: each name is met once, in the order of the text, and compared with the
  name that followed the last one before it is found by its bytes. The
  values are read into locals and the object is built when it is over. From a
  `JsonElement` you already hold, the members are looked up in the element, which
  is the other way round: 553 µs against 819 µs for
  `JsonSerializer.Deserialize(element)`. For an array in a stream the bytes of
  one element at a time are kept, so memory does not grow with the length of the
  array. A property is looked up by its UTF-8 name, which is made when the
  method is compiled, so a read does not allocate for a name.
- **The buffers are reused.** `Json.ToText()` and `Json.ToUtf8()` keep one for each thread, the
  streaming reader rents its buffer from the array pool and doubles it only
  when one element does not fit.

[Measurements](measurements.md#json) has the table.

## Limits

- There is no `JsonNode`. The depth of a document is 64, as the defaults of
  `Utf8JsonReader` and `JsonDocument` have it. A parsed `JsonElement` is read from
  the document, and text, bytes and streams straight from the reader, with the
  [difference](#reading-text-and-reading-a-parsed-element) listed above.
- No polymorphism: a member is read and written as the type it is declared
  with, apart from `object` on writing, which is written as the class it
  holds. There is no `$type`.
- No `JsonSerializerOptions`: no comments or trailing commas in the input, no
  numbers in strings, no case-insensitive match beyond the naming policy, no
  indentation from `Json.ToText`. Only `[JsonPropertyName]` and
  `[JsonIgnore]` of the attributes of System.Text.Json are honoured
  ([above](#attributes-of-systemtextjson)); `[JsonConstructor]`, `[JsonInclude]`,
  `[JsonPropertyOrder]`, `[JsonConverter]` and the rest are not. On reading,
  `[SourceName]` gives a member another name to be found under.
- `[JsonIgnore]` with `WhenWritingNull` or `WhenWritingDefault` reads the
  member and always writes it.
- `Stream` over a stream reads it with `Read` and `StreamAsync` with
  `ReadAsync`.
- Inside a namespace under `IsomerAce` the name `Json` is the
  namespace `IsomerAce.Json` before it is the class in it, so write
  `using Json = IsomerAce.Json.Json;` after the `namespace` line
  there. Code in any other namespace is not affected.
- On .NET Framework the library uses the System.Text.Json of the application,
  at least 8.0.5, and the text it writes is equal to the serializer of that
  version.

[Back to the README](../README.md)
