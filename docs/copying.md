# Deep copies

```csharp
using IsomerAce;

Order copy = Mapper<Order>.DeepCopy(order);
Order same = Mapper.DeepCopy(order);           // the type is taken from the argument
```

The two calls are one: `Mapper.DeepCopy(value)` is `Mapper<T>.DeepCopy(value)` with
`T` taken from what the argument is declared as, and everything on this page
holds for both.

`Mapper<T>.DeepCopy` returns a graph that is equal to the original in every field and
shares no object with it that can change. Every object that can be reached from
the value is copied once: two references to one object in the original are two
references to one copy, and a graph with a cycle is copied with its cycle. A null
gives null.

It is an exact copy, not a mapping. Objects are copied field by field, private
fields and the fields of base classes included, and no constructor, setter or
other code of the copied classes runs. A class needs nothing for it: no
parameterless constructor, no public setters, no attribute. Records, classes
with read-only fields and init-only properties, anonymous types, tuples and
structs are copied as they are. The class of each copy is the class the object
has at run time, whatever the field or the type argument is declared as: a field
of type `Shape` that holds a `Circle` gives a `Circle`, and a field of type
`object` or of an interface likewise.

The examples use these classes:

```csharp
public sealed class Address
{
    public string City { get; set; } = "";
}

public sealed class Line
{
    public string Product { get; set; } = "";
    public int Quantity { get; set; }
}

public sealed class Order
{
    private readonly List<Line> _lines;

    public Order(int id, Address address, IEnumerable<Line> lines)
    {
        Id = id;
        Address = address;
        _lines = [.. lines];
    }

    public int Id { get; }
    public Address Address { get; }
    public IReadOnlyList<Line> Lines => _lines;
}
```

```csharp
Order order = new(7, new Address { City = "Oslo" }, [new Line { Product = "Anvil", Quantity = 2 }]);

Order copy = Mapper<Order>.DeepCopy(order);

copy.Address.City = "Bergen";       // order.Address.City is still "Oslo"
copy.Lines[0].Quantity = 5;         // order.Lines[0].Quantity is still 2
```

`Order` has no way to set its `Id`, no parameterless constructor and a list
that it holds in a read-only field, and is copied all the same. Its constructor
does not run for the copy.

## What is copied

- **Objects of classes**, field by field. An object of the class `object`
  itself gives a new `object`.
- **Structs with a reference in them**, where they lie: in a field, in an array
  element, in a box. A box of such a struct is a new box.
- **Arrays** of every rank and lower bound: a new array of the same class, bounds
  and length, each element copied. An array of numbers is copied as one block.
  A covariant array keeps its class: an `Animal[]` field that holds a `Dog[]`
  gives a `Dog[]`.
- **`Dictionary<TKey, TValue>` and `HashSet<T>`**, the classes themselves: see
  below.
- **Every other collection**: see below.

A reference to an object met before is the copy made before, whatever kind of
object it is: a class object, an array, a box, a dictionary or a set.

```csharp
public sealed class Node
{
    public string Name = "";
    public Node? Parent;
    public List<Node> Children = [];
}

Node root = new() { Name = "root" };
root.Children.Add(new Node { Name = "child", Parent = root });

Node copy = Mapper<Node>.DeepCopy(root);
// copy.Children[0].Parent is copy, not root
```

A copy does not use the stack for the depth of the graph: a `LinkedList<int>` of
a million nodes, a chain of a million objects that each hold the next, and a
tree a hundred thousand levels deep are copied, in time that grows with the
number of objects.

## What is passed on as it is

These are not copied. The copy holds the same object or value.

- **Values with no reference in them**: numbers, `bool`, `char`, enums,
  `decimal`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, `DateOnly`,
  `TimeOnly`, pointers and native integers, and any struct all of whose fields
  are such. A box of one of these is passed on too.
- **`string`.**
- **Delegates.** The copy of an object with an event has the handlers of the
  original; the object a delegate calls is not copied.
- **Reflection objects:** `Type`, `MemberInfo` and what derives from it,
  `Assembly`, `Module` and `ParameterInfo`.
- **Any object of a class that has a finalizer**, its own or inherited, other
  than the one of `object`. It owns something outside the graph that a copy
  would release a second time. That covers `SafeHandle` and what derives from it,
  `WeakReference`, `WeakReference<T>`, `Thread`, `FileStream` and
  `ThreadLocal<T>`, and also every `System.ComponentModel.Component` and
  `MarshalByValueComponent`, which `DataSet` and `DataTable` derive from: a
  `DataTable` in the copy is the original's table, and a row added through either
  is in both. An object that holds one of these is copied, but shares it: a
  `ConcurrentBag<T>` keeps its items in a `ThreadLocal<T>`, so its copy is the
  same bag, and a `TaskCompletionSource<T>` passes on its `Task`.
- **A short list by name**, each with its reason in the code: `Task`,
  `CancellationTokenSource`, `CultureInfo`, `Encoding`, `StringComparer`, the
  classes derived from `EqualityComparer<T>` or `Comparer<T>` (the default
  comparers are compared by reference inside collections), `DBNull`,
  `System.Reflection.Missing`, `AppDomain`, `System.Threading.Timer`,
  `AsyncLocal<T>`, `ConditionalWeakTable<TKey, TValue>`, and, in the .NET 10
  build, `System.Threading.Lock`. Each holds for the classes derived from it.
- **COM objects**, and on .NET Framework a transparent proxy.
- **What you name** with `Mapper.ShareOnCopy`, below.

## Collections

`Dictionary<TKey, TValue>` and `HashSet<T>` are built anew, sized for their
entries, with the comparer of the original and the copies of the keys and values. A key
that is compared by reference, or whose hash code depends on its own identity,
is therefore found in the copy. The comparer goes through the copy like any
other object: the default comparers and `StringComparer` are passed on, and a
comparer class of your own is copied once, however many collections share it.

The entries are added in the order the original enumerates them. Where the keys
and the comparer are passed on as they are (strings, numbers, a `Guid`, an enum,
the default comparers) a dictionary is filled at once. Where the keys or the
comparer are copied, it is filled when every copy is complete, so that
`GetHashCode` and `Equals` of a key and of the comparer see complete objects.
These fills run from the collection reached last to the one reached first, so a
dictionary or set that is first reached through the keys or the comparer of
another is filled before that other one.

```csharp
public sealed class Key
{
    public string Id = "";
}

Key key = new() { Id = "a" };
Dictionary<Key, string> byKey = new(ReferenceEqualityComparer.Instance) { [key] = "first" };

Dictionary<Key, string> copy = Mapper<Dictionary<Key, string>>.DeepCopy(byKey);
Key copiedKey = copy.Keys.Single();
// copy[copiedKey] is "first"; copiedKey is not key
```

`ReferenceEqualityComparer` is in .NET 5 and later. On .NET Framework a comparer
of your own that compares by reference does the same.

Every other collection is an object like any other and is copied field by
field: `List<T>`, `Queue<T>`, `Stack<T>`, `LinkedList<T>`, `SortedDictionary`,
`SortedSet<T>`, `ConcurrentDictionary`, the immutable collections, a collection
class of your own, and a class derived from `Dictionary<,>`. That is right for
any collection that does not place its items by hash code or comparer, and for
one that does when its keys are values, strings or objects that are compared by
content. For one placed by hash with keys that are compared by reference, see
[the limits](#limits).

## Registering how a class is copied

```csharp
Mapper.ShareOnCopy<ILogger>();                                   // a logger held in a field is the same logger in the copy
Mapper.CopyWith<Connection>(connection => connection.Clone());  // a connection is copied by its own method
```

`Mapper.ShareOnCopy<T>()` passes on objects of `T`, of a class derived from it, or
implementing it, as they are: a logger, a connection, a service held in a
field. If `T` is a struct, its values are left as they are wherever they lie.

`Mapper.CopyWith<T>(Func<T, T> copy)` copies objects whose class is `T`, derives from it
or implements it with the function. What it returns is the copy for every
reference to that object in the graph, and the fields of that copy are not
followed: the function makes it whole. The copy may be of another class than
the original, a `FrozenPolicy` for a `MutablePolicy` held in a field of type
`IPolicy` for instance. A function that returns null is an
`InvalidOperationException` that names the type, and so is a copy that the
field, element or value it goes to cannot hold: a field declared as the
original's own class, for example. A function may call `Mapper<T>.DeepCopy`: that is a
copy of its own, and does not disturb the one that called the function. Called
on the object the function was given, it calls the function for that object
again, without end, until the process stops on a stack overflow, which cannot be
caught: copy the fields of that object instead. If `T`
is a struct, its values are put through the function wherever they lie, a
`Nullable<T>` that has one included.

```csharp
public sealed class Report
{
    public string Title = "";
    public Clock Clock = new();
    public List<Line> Lines = [];
}

Mapper.ShareOnCopy<Clock>();
Report copy = Mapper<Report>.DeepCopy(report);
// copy.Clock is report.Clock; copy.Lines is a list of its own
```

Where an object matches more than one registration, the one for its own class
or its nearest base class wins; otherwise the latest of the others, an interface
for instance. A registration overrides the rules above: a function registered for a class that
would be passed on, a comparer of your own for instance, is used.
Registrations hold for copies made after the call, also for classes copied
before. The later of two registrations for one type wins, and `ShareOnCopy` and `CopyWith`
for one type replace each other. Both are safe to call from any thread at any
time, as `Copy` is. A copy that has started keeps the registrations that were
in force when it started.

Registrations are global to the process.

## Against the mapper

`Mapper<Draft>.Map(draft)` is a copy one level deep, by public members:
it needs a constructor and setters or constructor parameters, and a member whose
value has the member's type is passed on as it is. `CopyCollections()` gives the
collection members collections of their own with the same elements, which are
still shared. `Mapper<T>.DeepCopy` copies every object that can be reached, whatever its
members, and uses no constructor. Use the mapper where the copy is to differ from
the original (other names, other types, members left out); use `Mapper<T>.DeepCopy`
where it is to be the same. See [a copy with collections of its own](objects.md#a-copy-with-collections-of-its-own).

## Limits

- **Events and delegates.** The handlers of an object are the original's: the
  copy of an object with an event calls the same delegates, and so the same
  objects, as the original does.
- **Collections placed by hash, other than `Dictionary` and `HashSet`.** They
  keep the hash codes they stored. A key whose hash code depends on its own
  identity has another hash code in the copy, so the copy of a `Hashtable`, a
  `ConcurrentDictionary`, a class derived from `Dictionary<,>` or an immutable
  hash collection with such keys does not find them, other than by chance
  where the new hash code leads to the place the stored one led to. Register
  the collection with `Mapper.CopyWith` and build it from the copies of its
  keys.
- **Handles are numbers.** An `IntPtr`, a `GCHandle` or a pointer is copied as
  the number it is. A class that holds a handle object (a `SafeHandle`, a
  `ManualResetEvent`) shares it with the original.
- **Objects that are known by an id.** A `ReaderWriterLockSlim` is copied field
  by field, id included, so a lock taken on the copy shows as held on the
  original too. Register such classes with `Mapper.ShareOnCopy`.
- **Boxed values.** A box of a struct with no reference in it is passed on: a
  field of type `object` or of an interface that holds one holds the same box in
  the copy. A struct that changes itself through an interface method, called on
  that field, changes it for both.
- **Keys that are equal once copied.** Where two keys of a `Dictionary` or
  `HashSet` compare equal in the copy (a `Mapper.CopyWith` function that gives one copy
  for two of them, for instance), `Mapper<T>.DeepCopy` throws the `ArgumentException`
  that the collection throws for a key added twice.
- **Keys that read a collection that waits for its fill.** A key whose hash code
  reads a dictionary or set whose keys or comparer are copied, and which was
  reached before the collection that holds the key, sees that one empty when
  the key is hashed.
- **A copy made while another thread changes the graph.** A copy reads the
  graph as it goes and does not lock it. If the graph is changed meanwhile, the
  copy is not the copy of any one state of it, and an enumeration of a
  collection may throw. Copy a graph that nothing changes.
- **Statics.** Static fields are not copied.
- **Overlapping fields.** A class or struct with explicit layout in which a field that
  holds a reference lies at the same `FieldOffset` as another field of its class
  is a `NotSupportedException` that names the class and both fields; register it
  with `Mapper.ShareOnCopy` or `Mapper.CopyWith`. Overlapping fields that hold only values are
  copied. Only equal offsets are looked for, not partial overlaps.

## What it costs

Each class is compiled on first use into a method that completes its copy, and
that method is kept: the first copy of a class takes longer, and later ones look
up nothing by name or by reflection per object. A registration makes every plan
be made again, so register at start-up.

Memory is the copies and a table of what has been copied. On .NET 8 and later the
first 16 entries of that table lie on the stack of the call, so a graph of up to
16 objects is copied without one on the heap. A larger graph uses a table that a
thread keeps for the next call, empty; one that has grown past 32,768 entries is
not kept after the copy. After a copy that failed, the next call on the thread works, and
nothing of the graph is kept alive.

The time and memory of a copy, against hand-written code and against other
libraries, are in [the measurements](measurements.md#deep-copies): about two to
three times the time of hand-written code, and about the memory the copy needs.

[Back to the README](../README.md)
