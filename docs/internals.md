# How it is built

One engine, in three parts.

- **The plan** (`Planner`) decides what a target is made from: which
  constructor, which value for each member, which conversion, which nested
  objects. It knows nothing about where values come from.
- **Sources** (`MapSource`) say which values exist and emit the code that
  reads one: a column behind `IsDBNull`, a member behind a null check on its
  owner, a key behind `TryGetValue`. A source can be general or tuned.
  `RecordSource` reads any `IDataRecord` through the interface; `ReaderSource`
  does the same for one reader class with calls bound to that class. The tests
  hold them to identical results, so a tuned source can only be faster.
- **Back ends** write a plan down: as IL (`PlanEmitter`) for the compiled
  mappers, as an expression tree (`PlanExpressions`) for query providers.
  Both need a JIT. The plan is built so that a third back end could write it
  down as C# at compile time, which is what Native AOT would take.

A source whose type does not say its shape (a row, a table, a reader) plugs in
as a source kind. The database layer registers its kinds when the library
loads; each finds the compiled method for the columns in front of it. That is
how `Mapper<T>` serves rows and objects alike without the engine knowing about
databases.

A CSV file is one more reader. `CsvReader` is a `DbDataReader` whose fields
are text; the reader source asks it for each field as the type the member
wants, so a number is read from the bytes of the file with no string in
between. A bulk insert turns that round: `ObjectReader<T>` presents objects as
a reader, and one reader per destination column converts each value to the
column's type with the same compiled conversions a query uses.

CSV is written by a [target](targets.md) like any other (`CsvTarget`): its writer,
`CsvWriter`, puts the header before the first row and checks each row against it.
A row whose names are the header's in another order is written as it comes, and
`CsvRowOrder` moves its fields to their columns when it ends.
It asks the items for their names first (`Writable<TWriter>.RowNames`), so a list
or a reader without rows still has a header; a dictionary has none until its
first row.

An input (`Json.From`, `Csv.File`, `source.Items`) is one more source kind,
`InputKind`: `Mapper<T>.Map(input)` calls the member of `IInput` that has the
same name, through a method made for the input's own type, so that a struct is
not boxed and nothing is allocated for the call that a direct read would not
allocate. An output goes the other way round: `Mapper.Write` finds, for the
type of the item and the shape of the output (its writer, name and result
types), the calls that write it, made once and kept; the output makes or takes
the writer, and the item is written to it through the method of the target.
The loop that hands objects out one at a time (`ItemStream`, `Streams`) is
one for readers, sequences and inputs.

So a rule is written once and holds for rows, objects, dictionaries and
queries, and a new source works with everything the engine already does.
Folding many items into fewer objects is such a rule: written once, it
holds for rows, flat objects and dictionaries. A streamed fold runs the same
compiled step as a buffered one. Only the state of the run differs: it
finishes a parent when another key comes, forgets what it held of it, and
keeps the keys of the parents handed out. The abstraction exists only while a mapper is generated: the IL for a reader is
what a generator written for readers alone would produce, and measures the same.

## Sources of your own

A `Source<TItem>` written by a caller sits on the same contract as the built-in
sources. For each compilation the engine makes a `UserSource<TItem>`, a
`MapSource` that holds the caller's source and answers `Find` with a
`UserValue<TItem>`: one `SourceValue` that wraps what the caller described
(`Of` or `Try`, `Unless`, `Or`, `At`) and what the planner asked for on top of
it (`As`: a conversion, a nested method, an element method). A value is
equal to another that wraps an equal description and the same step, which
the planner needs to know that two finds are one value.

The value emits the read as a direct call where the delegate's method can be
called directly (a static method, a method of an object, an extension method
closed over its first argument), and as a call of `Invoke` on the delegate,
held as a constant, for any other. Nothing is looked up for each value.

A user source has a failure reporter: a static method, so the source it hands
a failure to is the compiled method's second constant (`MapSource.ReporterState`).
A nested object's or an element's method is made with the outer one, and one
whose type is being compiled further out is looked up when it is first used.
Methods are kept in the `Source<TItem>` instance, one for each target type and
kind, and made under a lock that a cache hit does not take.

A `ReaderSource` is the other kind of source of one's own: its values arrive in the
order the reader meets them, can be read once, and the reader is passed by
reference to every call, so it may be a ref struct. `ReaderMapSource` is its
`MapSource`. It answers `Find` for every name, with a `ReaderMember`: the value
that stands for the local the member's value is read into. Its `As(wanted)` fixes
the read (`ReaderRead`: the caller's own read, or a method of its own for an object,
a list or a dictionary, held through a `ReaderMethod` where the type contains itself),
`EmitProbe` tests the local, `EmitLoad` loads it. The planner decides as it does for any source. The emitter has one opening for it: after the try block is opened, and
before the body that constructs and assigns, a source that `ReadsAhead` is handed
the plan (`EmitReads`) and emits the member loop, which reads each member that
arrives into its local, sets the failure step to that member, and treats a null as
no value. The body that follows is the body of any source and loads the locals; a
local that was never set is a missing value. A name that two members ask for is one
entry, read once; a member with more than one name keeps in a second local the place
of the name it was read under, so that a worse name arriving later is skipped.
`PlanEmitter.CreateReading` takes the reader's type and the caller's delegate type
where `Create` takes them from the generics; lists and dictionaries are loops
emitted in IL by `ReaderLoops`, since a helper would be generic over a type that
may be a ref struct. Nothing is emitted into a method of another source for this:
`ReadsAhead` is false for them, and a call of a delegate that takes the reader by
reference is a direct call where the delegate's method can be called directly, as
for any other.

A source says which of its items is null (`IsNull`) and which cannot be read
value by value (`NotAnObject`). Whether a class overrides either is found once
for each class. `UserSource<TItem>` then tells the emitter, which asks only
then: the method returns at once for a null item (where the target has a null),
and calls `NotAnObject` after it, in every method that builds an object from the
item's values. A refusal is thrown as an exception of the engine's own, before
the method's try block where a nested method can have been the caller: the
caller's reporter names the member, as it does for any failed read. The method
the root of a mapping calls is wrapped for a source that refuses items, which
reports the refusal as the type that could not be read; the nested path calls
the unwrapped one. A fill and a step of a fold are called only by the root, and
report inside their own try block. An element that is a single value (a number, a
text, a list of them) is made by a method of its own that has no reporter, so
that the collection (`CollectionMaps.MapToList`, `MapToArray`, `MapToHashSet`)
names it by its place, unless the source has reported it.

A source says which members of a target it reads and under which names
(`Includes`, `NamesOf`). Whether a class overrides either is found once for each
class; `MapSource.NamesMembers` then tells the planner, which asks only then.
The planner takes the members of a type from `TargetBinding`, which keeps nothing
per source, and puts each through `MapSource.NamesOf` as it builds a plan:
a member the source leaves out is dropped, the others are copied with their new
names (`TargetMember.With`, `CollectionMember.With`), and a key's names the same
way. A constructor parameter that matches a dropped member has no source. A property
that has no setter and that a constructor parameter of its name stands for is asked about
too (`TargetBinding.ConstructorOnlyMembers`), for a type that its parameterless constructor
does not build. The
answers are held by the `UserSource<TItem>` of one compilation, so another
source or a row mapped to the same type sees the engine's own names. A method
that does not ask costs nothing: the plan is the one it was.

A constructor parameter that declares a default value is passed it where the
source has none (`TargetBinding.DeclaredDefault`). Where the plan knows there is
no value it is a constant; where the item decides, the emitter stores the
default in the argument's local before the reads, and a read that finds nothing
leaves it.

A registered source is one more way `MapSources.For` answers: a type with a
registration is read through a fresh `UserSource<TItem>` for each compilation.
Everything else that asks what a type is as a source agrees: a registered
type is not a sequence (`Routes`), not a dictionary read by key (`KeyedFolds`),
not a collection to map element by element (`CollectionMaps`), and not a
source kind. Folding and streaming a user source run the compiled step of
the fold, as for rows. [Your own sources](sources.md) describes it from outside.

## Targets

A `Target<TWriter, TName>` sits on the same contract, read the other way. What
a source says about its values is consulted for writing too: `MapSource.Named`
lists the values of a source with their names (the readable members of an
object, the columns of a row, the keys of a dictionary, the names of a user
source), and `Inside` gives the values inside a member that is an object, for
writing it flat.

The names a plan flattens are checked as it is made (`RefuseRepeatedNames`), for
every target alike: `SameName` says when two names are one, and `RepeatedNames`
what the caller can do about it, or null for no check. `CsvTarget` compares
without case, as its reader does, and has a second instance without the check for
a file whose names are those of `CsvOptions.Columns`.

A plan is made first, as data (`WritePlan`): for each value, how it is written
(a put, a conversion then a put, a run-time class, a call of another method,
flattened, left out). `WritePlanner` makes it by the rules in
[Writing to targets](targets.md#how-a-value-is-written). `Names` and
`Unwritten` are answered from the plan, not from a second walk. A value is read
into a local through the planner's own `Read`, so a conversion is the one a
mapper uses. `PlanEmitter` writes the plan down as IL, with the `Emitter`'s own
way of reading a value and of reporting a failure.

The registrations are held as delegates in the target and called like a
source's reads: directly where the method can be called directly, through
`Invoke` on a constant otherwise. A name is made by the name function when the
method is compiled and is a constant, in a typed holder for a struct, so that
it is read with a field load and not unboxed.

The planner is where the target's say about members is asked, once for each
member as a plan is made: `SourceValue.Member` is the property or field a value
of an object source is (null for a column, a key or a user source's value),
`Includes` decides whether it is in the plan at all, and `NameOf` makes its
name. A dictionary's keys are named at run time through the target's key
function and a bounded cache, not by the plan. Open puts are asked from
`WritePlanner.Classify`, after the exact puts and before the conversions, once
for each type and target; an answer is kept, null too. `PutNull(put, members:
false)` is two fields of a plan: `ObjectWrite.NullMember`, what a member that
holds null is written as, and `NullValue`, what a null entry of a dictionary is,
so that the emitter picks one by the plan it is in.

The compiled methods are kept in a table in the target, one for each source
type and for named or element use, made under a lock that a hit does not
take. A type that contains itself is looked up as it is first reached, and
methods are published only when the outermost compile succeeded. A nested
object, a collection, a dictionary and an object met at run time are written
through methods held in the target, never through a mapper. The one place that
asks whether a type is a source kind is `WriteKinds`.

A compiled write method takes the depth as its last argument: how many
objects, collections and dictionaries the item is inside. The method of an
object, a collection or a dictionary is a level. It begins with
`if ((depth & 15) == 0 || depth >= 1000) WriteGuard.Check(depth, 1000)`, which
fails at depth 1,000 and looks at the stack
(`RuntimeHelpers.EnsureSufficientExecutionStack`) at depth 0 and at every 16th
level, and it hands depth + 1 to what it calls: a nested method, the helper
that walks a collection or a dictionary, the lookup for a value declared as
`object`, a source kind's method for a row. The method of a single value is no
level: it checks nothing and hands on the depth it was given. Nothing is kept
for the thread and no method has a try block for the depth, so a level costs
two comparisons.

The 1,000 is the target's limit, the `maxDepth` its constructor took
(`WriteGuard.DefaultMaxDepth` where it was given none), and the emitter writes
it into the method as a constant: no field is read for it. That is sound
because a compiled write method belongs to one target. Every table of methods
(`WriteTable`) is made for a target and asks that target for the number when it
compiles: the target's own table, the table for each shape of rows, records and
readers (kept in the table that met the shape, and made for that table's
target), and the table for a source that is not registered, which the source
keeps by the target it is for. So two targets with different limits share no
method, and nothing looks a method up by anything but its target. The JSON
target gives the writers it makes a `JsonWriterOptions.MaxDepth` of the limit
plus one (the writer counts the array around the items of `WriteAll`, which is
no level here), so that the check a caller meets is this one; it can know its
limit only from its own constructor argument, as it uses nothing of the library
that a caller cannot.

What starts a write from outside the compiled methods gives 0: `Mapper.Write`,
each item of `WriteAll` and `WriteAllAsync`, each row of a reader or a table,
the delegates that `For` gives. Where the collection of `WriteAll` is written
by a compiled method, that method is given -1, so that its elements are at 0 as
well. A write that a put starts is at 0 again.

The limit is a number, and not the size of the stack, for two reasons. It is
the same on every runtime and operating system. And an exception that passes N
frames of dynamic methods takes time in proportion to N squared on .NET 8 and
on .NET Framework, so a graph that contains itself, which fails after 1,000
levels in milliseconds, would take about two seconds on .NET 8 and half a second
on .NET Framework to fail from the end of a stack of 8 MB. The look at the stack
is for a thread with a small stack, for a write that begins deep in one, and for a target whose limit is more than the stack holds:
such a write ends where the stack is nearly full, with the same message. It is
made at every 16th level because the frames of 16 levels are small beside what
a runtime holds back when it calls the stack sufficient: about 128 KB on .NET 8
and .NET 10, half of the stack on .NET Framework. A level takes less than a
kilobyte of stack where its object has 16 values or fewer. The method of an
object with more values (`WriteGuard.WideObject`) is the exception: a runtime
keeps every value such a method reads on the stack once there are enough of
them (some dozens on .NET Framework and .NET 8). With 1,000 values that is 20
bytes for each `int`, 40 for a `string`, 48 for an `int?` and 56 for a `decimal`,
tens of kilobytes for each level, so that method looks at the stack on every
level.

A row, a table or a reader plugs in as a source kind for writing, as it does
for mapping: the kind finds the method for the columns in front of it, kept in
the target with the lookup of `RowMappers<T>` (a hit compares the columns and
takes no lock; at most 128 shapes of each kind). Adding a shape to a full cache
evicts only the oldest insertion; hits do not change the order. A miss is
checked again under the publication lock, so simultaneous misses share one
entry. Each shape is compiled by its
own table, built as for a source that is not registered. A source that is not
registered is written by a table of its own, so that an item inside an item is
read through the same source and nothing is shared with the registry.

Object pairs and row entries publish their compiled methods once under a
lock; a hit reads the published method without taking that lock. A nested
object is emitted as a call of its pair, so compiling mutually recursive
object pairs does not acquire the other pair's compilation lock. Configuration
is still a start-up operation, before other threads use that pair.

Reference-preserving maps keep a small table on the thread between calls.
The outermost call clears it, or drops it if it held more than 1,024 entries,
also when mapping fails. Nested calls keep sharing it until that outermost
call ends, so references and cycles retain their meaning.

## The JSON source and the proof project

JSON is a [source](sources.md) and a [target](targets.md) of the library's own
(`JsonSource` and `JsonTarget`, in `IsomerAce/Json/`), and the input and the
outputs that `Json.From` and `Json.ToText`, `ToUtf8` and `To` give (`JsonInput`
and `JsonOutputs`, in the same folder), written on the public API that is open
to a caller and nothing else: the [input](sources.md#an-input-of-your-own) and
[output](targets.md#an-output-of-your-own) contracts are those a caller uses.
Two things hold that to account.

**The proof project.** `IsomerAce.PublicApiProof` is a class library
for .NET 10 that compiles the very same files, linked and not copied, against
the library as any other assembly sees it. It is not in the library's
`InternalsVisibleTo`, so it builds only while the JSON code needs nothing but
the public and protected members of the library. Its types also exist in the
library it references, so it silences the compiler's CS0436 and says why.
Nothing references it, and the two builds compile the same code. Four internal
files that use the framework alone are linked beside them, as other code uses them
too: the buffer kept on the thread (`Utf8Buffer`), what keeps the failure of
a writer or a stream apart from the message a reader puts around it
(`WriteFailure`), the types that are their text (`TextTypes`), and the text of a
dictionary's key (`KeyTexts`).

**One hook in the engine.** A `JsonElement` mapped to a class has to be read as
JSON without anyone registering a source, or it would be read as an object with
the properties `ValueKind` and so on. `MapSources.Registered`, which answers
`For` and `IsRegistered` for a type, finds none registered for a value type
named `System.Text.Json.JsonElement` and calls a separate method that is not
inlined, which registers `JsonSource.Default` under the registry's lock if
nobody has by then, and goes on as if it had been registered. This is the one
place where the engine knows about JSON. The type is compared by name, never
by `typeof`, so System.Text.Json is not loaded by an application that maps
rows, objects or a `DataRow`. The check runs when a method is compiled, never
per item. A source registered by the caller wins, before or after.

**What the JSON code uses of the engine.** `JsonSource` registers its scalars
as `Convert<JsonElement, X>` and its null and non-object answers as the
`IsNull` and `NotAnObject` hooks, its array as a conversion to a struct
sequence of the elements (`JsonArrayItems`: `Count` and the array's own struct
enumerator) and its object as one to a struct sequence of entries
(`JsonObjectEntries`), and `[JsonPropertyName]` and `[JsonIgnore]` through
`NamesOf` and `Includes`. `JsonTarget` registers its numbers, texts and enums as
puts, null as `PutNull`, and its attributes through `NameOf` and `Includes`.
It keeps no collection or dictionary code of its own: lists, arrays, sets and
dictionaries, as a root, an element, a member or a value, are the engine's, a
type such as `Uri` or `Half` is a single value because the source converts to it,
and a `JsonElement` that is kept is cloned by its conversion. What `JsonSource`
answers by shape (enums and the number types without a conversion of their own)
is one open conversion.

**Types that are their text.** `TextTypes` is the one list of the framework's
types with properties that are written as text all the same (`Uri`, `Version`,
`IPAddress`, `Rune`, and what derives from one), with their text and the method that reads
it. `Conversions` takes the reader from it after a conversion of the caller's,
`CsvTarget` the text, and `JsonTexts` both, for the target and the two sources.
A class derived from `Uri` with a public parameterless constructor is written as an object, except as CSV, and read as either.
`TargetBinding.IsOneValue` asks it too, so that none of them is built from columns with
their properties' names; `MapSource.IsOneValue` makes the exception, a constructor that takes
more by name than the first column, or a first column that cannot be read as the type. `Conversions.Add` tells `TextTypes`
of each conversion a caller registers (`Note`), as the JSON code cannot ask `Conversions`:
such a type is not handled by `JsonTexts`, so that the caller's conversion is found. A `Uri`
and a `Version` are JSON text whatever is registered.

**Keys with a member's name in front.** The keys of one dictionary on its own are not known when
its method is compiled. The method takes the members' own keys directly and counts what it found; where that is all
the dictionary has, or each member that is an object has a key of its own, it is done. Otherwise `KeyStarts` looks through
the keys, at the cost of one or two characters for most of them, for one that can have the name of such a member in front. Only
for a dictionary with one is `PrefixedKeys` called, which keeps a compiled method for each set of keys, up to 64 of them. The last few
sets of keys are kept as lists too, which the keys of the next dictionary are compared with, so that one with the
same keys and the same comparer costs no allocation. For other keys the dictionary is asked for each member's names, so that
its comparer decides which members have a key of their own, and which key that is: it is not used in an object as well. A dictionary whose count or keys cannot be had has no such keys.

**Objects put together from flattened names.** `PlanEmitter.Members` reads the values of a struct, or
of an object that a constructor makes, and notes the arrival of the first that is there:
a value that is null is none. Without one the object is not made and its member is not
assigned. A struct starts from the one its holder has, so what the source lacks is kept.
The call of the constructor stands in a try block of its own: one that refuses its arguments leaves the
member alone where a value is not in the source, is null or is an empty text, and else the error is let through.
An object that only a constructor makes, a struct and one from a dictionary is left alone, too, when it cannot be
planned (`ObjectPlan.Lenient`), as where a value has no conversion.
A class with a parameterless constructor is made when its first value arrives.

**The reader side.** Text, bytes and streams are not read through that source but
through a second one, `JsonReaderSource`, a [reader source](sources.md#sources-read-through-a-reader)
over `Utf8JsonReader` (`JsonRead<T>` is its delegate type). It registers the same scalars, with the
same reads written for the reader (`JsonReaderReads`), enums and the number types by one open read,
`JsonElement` and `object` through `JsonDocument.ParseValue`, and the same names through
`NamesOf` (the name `[JsonPropertyName]` gives, exactly, then each name as it is and as the naming policy
gives it) and `Includes`. `JsonNames` is what its `Lookup` returns and its `next` of `Members`
uses: the names as UTF-8, a guess of the name that follows the last one, a table of
the names by their bytes, and a plain comparison for a name that is escaped. What a failure says about
the whole of the JSON is told from the words the engine gives it and turned into the words `JsonSource`
gives for a parsed document. `JsonSource` keeps the one reader source of its naming policy, and for each type the
read that `TryFor` gave or that there is none; a type with none is read from a parsed document, and so is a
read that failed with anything but a `JsonException`: the same bytes (the span, the pooled transcoding or stream buffer, the
buffered element) are read again with `JsonDocument`, and what that gives is the answer. The
stream reader (`JsonArrayReader`) finds the bounds of one element with `TrySkip` on a second reader,
and gives a reader over exactly those bytes.

Two more changes to the engine came with it. A source can register an open
conversion (`Convert<TFrom>(Func<Type, Delegate?>)`): `UserSource<TItem>` asks
it in `As` after an exact `Convert` and the value as it is, and before rules 4 to 6, once for each
value type and wanted type in each method compiled (a nested type's method has its
own cache, so it may be asked again), and refuses a delegate that is not
a `Func<TFrom, W>`. And the cache of key names in a target's `WriteTable`
keeps at most 1,024 names, so that a dictionary keyed by ids does not grow it
for ever: a key that does not fit is named for the one write, with no eviction
and no lock on a hit.

**Collections, dictionaries and single values of a user source.** A target is
one value, not an object built from members, for `UserSource<TItem>` when the
source converts an item to it: a `Convert<TItem, T>` for exactly the type, or an
open conversion that answers for it (`IsSingle`, which asks through `Open`, the
cache that makes each question once in a method's compilation). So the root, an element, a
member and the value of a dictionary are made by the conversion, and
`NotAnObject` is asked only where an object is built. `UserValue.As` builds a
collection from a sequence of items (rule 5) and a `Dictionary<TKey, V>` from a
sequence of entries (rule 6) in one place: `SequenceForm` finds the sequence,
the value itself or the first registered conversion of it whose result is an
`IEnumerable<T>` or a struct that `foreach` takes, and `TargetOps` makes the step.
The interface form is a `CollectionStep`, which calls a `CollectionMaps.MapTo...`
method; the struct form is an `EnumeratorStep`, which stores the struct in a
local, calls its `GetEnumerator()` (and `Count`, or pushes -1) and calls
`CollectionMaps.EachTo...<TEnumerator, ...>`. Those methods are generic over the
enumerator, so the JIT makes a copy for each struct enumerator with direct calls,
and they hold the one `try` block of the loop (it cannot be emitted inline: the
evaluation stack of a value step is not empty), name a failing element by its
index or key and dispose the enumerator in a `finally`. Writing an item through a
target asks `IsNull` in `PlanEmitter.EmitNullItem`, after the test for a null
reference, only for a source that overrides it.

## Deep copies

`Mapper<T>.DeepCopy` ([deep copies](copying.md)) runs on a list, never on the call stack,
so a graph of any depth is copied in time linear in its number of objects.
`DeepCopier` is a struct on the stack of the call, passed on by reference, that
maps each original object to its copy by reference; its entries lie in the order
they were added, and a cursor walks those that have something to follow. On .NET 8
and later the first 16 entries are inline arrays in the copier itself, looked up
by comparing references one by one; past them, or where a dictionary or set waits to be filled, the entries move
to a `DeepTable`, written by hand, that hashes (`RuntimeHelpers.GetHashCode` and
`ReferenceEquals`). Most objects of a graph are met once, so the time of a large
copy goes to finding that an object is not in the table. Each bucket of the table
has a byte of eight marks, one of which the hash of an entry sets: an object whose
mark is not set is new, and neither the bucket nor an entry is read to find that
out; only one whose mark is set is looked for in the bucket's chain. The table
takes 37 bytes for each entry it has room for: 32 for the entry (the original, its
copy, the plan that completes it, its hash and the link of its chain), 4 for the
bucket and 1 for its marks. When it is full, arrays of twice the room are made and
filled before the table takes any of them, so that a table that memory runs out for
stays whole, and the thread can keep it for the next copy. A graph that stays on the stack is copied without hashing
and without writes to an array on the heap that the collector would track. To copy a
reference, a copy of it is looked up; an object not met before gets an entry in
the same step and its shell, and nothing is followed then. A dictionary or set
gets its shell first, since its comparer may be copied for it. The shell is the
copy before its references are followed: the fields that are followed are null in it, or still
point at the originals where `MemberwiseClone` made it. The loop takes the entries in order and completes each by the compiled
method of its class, which reads each field that can hold something copied from
the original, copies it by the same rule and writes it to the copy; a struct with
references in it is completed where it lies, by address. Where a field's declared
class is one whose shell is emitted code and the object is of exactly that class,
the method looks it up and makes its shell in place, with no call through its plan;
such an object reached from the one being completed is completed in place too, and
what it refers to gets shells and entries only, so that this goes one level deep.
For the elements of an array that have nothing to follow, the search of the table
is compiled into the loop as well. A `Dictionary<,>` or `HashSet<>` is a new empty one,
sized for the entries of the original, with the original's comparer or, where
that is not passed on, its copy. It is filled at once where its keys and its
comparer are passed on, and otherwise when the loop has no entry left, so that a
key is hashed when its copy and the comparer's copy are complete; these fills run
from the last noted to the first, so a collection reached through the keys of
another is filled before it.

A class has one plan, found by its `Type` in the registry: whether its objects
are passed on, how its shell is made, and its completion. The completion is
emitted by `DeepEmitter` as a `DynamicMethod` with `skipVisibility`, on first
use and under the registry's lock; making a plan compiles nothing (the struct
completion that a dictionary or set needs for its keys or values is compiled on
first use too), so a class that contains itself takes the plan object it already
has as a constant. Where a `Mapper.CopyWith` function is registered, its copy can be of
another class than the original, so each place a copy is written to checks that
it can hold it. Where a
field's declared class is sealed the method holds the plan of that class; for any
other slot it holds a `DeepSite`, which compares the class of the object with the
classes the slot has held (the first, then up to eight more) before asking the
registry. A field that holds only numbers, strings or other things passed on is
not touched. The shell of an object is made without its constructor: by a method
emitted per class (`GetUninitializedObject` and a copy of the fields that are not
followed) on .NET 10, by `MemberwiseClone` on .NET 8 and .NET Standard 2.0; a
one-dimensional array is a new array, with a block copy where its elements are not
followed.

`Mapper.ShareOnCopy` and `Mapper.CopyWith` make a new `DeepRegistry` with the registration added,
so the plans of the old one are dropped, and the copy that has begun keeps the
registry it began with. One `DeepTable` is kept per thread, taken out of the thread's
slot while a copy runs so that a copy begun by a function of yours or by a key's
`GetHashCode` has a table of its own, cleared in a `finally`, and not kept when it
has grown past 32,768 entries.

## The builds

The library is built three times: for .NET 8, for .NET 10 and for .NET
Standard 2.0, which .NET Framework 4.6.2 to 4.8.1, Mono and Unity load. The
source is the same but for the few places where a runtime has something
another lacks. Most of those are stand-ins in `Compatibility/`: classes and
extension members that supply what .NET Standard 2.0 lacks (`Index`, `Range`,
`ArgumentNullException.ThrowIfNull`, nullable attributes, `Lock` before .NET
9), so that the call sites do not change. All of the files there but
`Lock.cs` are compiled only for .NET Standard 2.0; `Lock.cs` is compiled for
every runtime before .NET 9. The rest is marked `#if NETSTANDARD2_0` (or
`#if NET10_0_OR_GREATER`) at the line. The .NET Standard build takes a few
Microsoft packages; the other two take none. One of them is System.Text.Json
(8.0.5, the lowest 8.0 without a known advisory) for the JSON source and target;
.NET 8 and .NET 10 have it in the framework. Nothing in the engine's start-up
touches it: it is loaded when JSON is used.

The rule is that every build gives the same results, with the same exceptions
and messages; only speed and memory may differ. The exceptions to it are
listed below, together with what the .NET Standard build lacks.

What the .NET Standard build does differently:

- No `DateOnly` or `TimeOnly`: the old runtime has none. Where the build runs on
  a runtime that has them (.NET 6 and 7) they are known by name, and are written
  as text in ISO 8601, and read from it. They are also made of their parts (a `Year`, a `Month` and a
  `Day` of a row, an object or a JSON object; `Ticks`, or `Hour`, `Minute` and so on), and written as them
  by a target that has no put for the text. `Half`, `Int128` and `UInt128` are known by name
  too (`JsonRuntimeTypes`), and are JSON numbers. So is a type of your own with one of those names, if it
  takes the format; one that does not is written in its default format. A `Rune`
  is known by name too, and is written as its text and read from it.
- No `IParsable<T>`: a type of your own is read from text by its public static
  `Parse(string, IFormatProvider)`, found by its signature.
- CSV is read without vector instructions. Whole numbers, plain decimals, a
  `float`, a `double` and ISO 8601 dates are still read from the bytes; GUIDs, time spans,
  dates in other forms and whole numbers over 18 digits go through strings on the
  way, which is slower and allocates. A `Version`, an `IPAddress` and a
  `BigInteger` are written as CSV through a string; a `float` and a `double`
  only where their digits must be checked with the framework's parser.
- A `float` or `double` is read from text by the library (`FloatingPointParsing`), as
  .NET Framework's own parser can be one step off and has no `-0`. The result is the number
  nearest to the digits, as on .NET 8: from an exact product where the digits
  and the power of ten are exact in a `double`, else from 64 bits of each, and where those do
  not say how to round, by comparing the digits with the middle between two
  numbers in whole numbers. A text with thousands separators is put to the
  runtime's parser first, which says whether it is a number. A JSON number is read so too; one too large is
  refused on .NET Framework, as System.Text.Json refuses it there.
- Written as text it is the shortest text that reads back as the same
  value, as on .NET 8; where the framework's parser does not read that text
  back, a longer one is written. Overflow, `-0`, NaN and infinity are the same.
- Async disposal and the async transaction steps (begin, commit, roll back,
  savepoints) run synchronously: the old runtime's base classes have no
  async forms of them.
- A bulk insert inside your transaction uses a savepoint when the provider's
  transaction has public `Save` and `Rollback` methods that take a name (and
  `Release`, where it has one). PostgreSQL's and SQLite's do; SQL Server's
  and MySQL's savepoints are set with statements, in every build.
- A SQLite column declared `date` takes a `DateTime` as a day and any other
  source as it is. On .NET 8 other sources are parsed as a date or refused.
- Text converts to a type when the type has a public static
  `Parse(string, IFormatProvider)`. On .NET 8 it is when the type implements
  `IParsable<T>`, so `Complex` does not convert from text on .NET Standard.
  `IntPtr` and `UIntPtr` do.
- Tested on .NET Framework 4.8 only. A project on 4.6.2 to 4.7.1 with
  `packages.config` may need binding redirects and the `netstandard` facade,
  which SDK-style projects get by themselves.

## Running the tests

The tests are built for .NET 8 and .NET 10, and on Windows for .NET Framework
4.8, which runs the .NET Standard build. Each runs on its own runtime, so all
must be installed; `-f net8.0`, `-f net10.0` or `-f net48` runs one.

`dotnet test IsomerAce.slnx` runs everything. The unit tests need
nothing but the SDK. The server tests are in
`IsomerAce.IntegrationTests`, and fail without their servers.
They work in temporary tables; the few that need a real table (a trigger
cannot sit on a temporary one, and a second connection cannot see it) make it
in the database they are given and drop it again, as they do a stored procedure. One test waits out SQL Server's 30-second bulk copy limit and
runs only when `ISOMERACE_SLOW_TESTS` is `1`. A few copy from one server to
the other; where only one is there, `ISOMERACE_ONE_SERVER=1` skips them.

- SQL Server: `ISOMERACE_SQLSERVER`, default the local default instance with Windows authentication.
- PostgreSQL: `ISOMERACE_POSTGRES`, default a local database, user and password all named `isomerace`.
- MySQL: `ISOMERACE_MYSQL`, default the same names. The user needs all rights on that database and no others.

On GitHub, `.github/workflows/ci.yml` runs all of it on every pull request
and before every release, with PostgreSQL, MySQL and SQL Server started as containers beside the jobs.
The SQL Server job runs only where the repository variable
`ACCEPT_MSSQL_EULA` is `Y`: starting that container accepts Microsoft's
licence terms for it, which is for the owner of a repository or fork to do.

## Releasing

`.github/workflows/release.yml` runs on every push to `main` (and on a tag
`v<major>.<minor>`, or by hand): the whole of CI first, then build, sign the assembly, pack, sign the package,
verify both signatures on the package itself, and push to
[nuget.org](https://www.nuget.org/packages/IsomerAce). The
version is the major and minor from the project file with the run number as
the patch. Signing is by SSL.com eSigner through `build/sign-with-esigner.ps1`;
what the workflow needs set up is listed at its top.

[Back to the README](../README.md)
