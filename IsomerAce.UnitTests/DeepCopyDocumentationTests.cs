using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>
/// The examples of docs/copying.md as they are written there, and each claim of the page that
/// no other test of the copy proves. Registrations are global, so each test registers classes of
/// its own that no other test copies.
/// </summary>
public sealed class DeepCopyDocumentationTests
{
    // The classes of the page.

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
            Constructed++;
        }

        public static int Constructed;

        public int Id { get; }
        public Address Address { get; }
        public IReadOnlyList<Line> Lines => _lines;
    }

    public sealed class Node
    {
        public string Name = "";
        public Node? Parent;
        public List<Node> Children = [];
    }

    public sealed class Key
    {
        public string Id = "";
    }

    public interface ILogger
    {
        void Log(string text);
    }

    public sealed class FileLogger : ILogger
    {
        public List<string> Lines = [];

        public void Log(string text) => Lines.Add(text);
    }

    public sealed class Connection
    {
        public string Name = "";
        public List<string> Pending = [];

        public Connection Clone() => new() { Name = Name };
    }

    public sealed class Worker
    {
        public ILogger? Logger;
        public Connection? Connection;
        public List<string> Notes = [];
    }

    public sealed class Clock
    {
        public int Ticks;
    }

    public sealed class Report
    {
        public string Title = "";
        public Clock Clock = new();
        public List<Line> Lines = [];
    }

    [Fact]
    public void TheOrderExampleIsCopiedWithNoWayToSetItsId()
    {
        Order order = new(7, new Address { City = "Oslo" }, [new Line { Product = "Anvil", Quantity = 2 }]);
        int constructed = Order.Constructed;

        Order copy = Mapper<Order>.DeepCopy(order);

        copy.Address.City = "Bergen";       // order.Address.City is still "Oslo"
        copy.Lines[0].Quantity = 5;         // order.Lines[0].Quantity is still 2

        Assert.Equal(constructed, Order.Constructed);
        Assert.Equal(7, copy.Id);
        Assert.Equal("Oslo", order.Address.City);
        Assert.Equal(2, order.Lines[0].Quantity);
        Assert.Equal("Anvil", copy.Lines[0].Product);
        Assert.NotSame(order, copy);
        Assert.NotSame(order.Lines, copy.Lines);
        DeepCopyChecker.Check(order, Mapper<Order>.DeepCopy(order));
    }

    [Fact]
    public void TheCopyWithTheTypeTakenFromTheArgumentIsTheSameCopy()
    {
        Order order = new(7, new Address { City = "Oslo" }, [new Line { Product = "Anvil", Quantity = 2 }]);
        int constructed = Order.Constructed;

        Order same = Mapper.DeepCopy(order);

        Assert.Equal(constructed, Order.Constructed);
        Assert.NotSame(order, same);
        Assert.NotSame(order.Address, same.Address);
        DeepCopyChecker.Check(order, same);

        // Declared as a base class, as object or as an interface: the copy is of the class the value has.
        Shape shape = new Circle { Name = "c", Radius = 2 };
        object anything = new Line { Product = "Nail", Quantity = 3 };
        IReadOnlyList<Line> lines = new List<Line> { new() { Product = "Bolt", Quantity = 1 } };

        Shape shapeCopy = Mapper.DeepCopy(shape);
        object anythingCopy = Mapper.DeepCopy(anything);
        IReadOnlyList<Line> linesCopy = Mapper.DeepCopy(lines);

        Assert.Equal(2, Assert.IsType<Circle>(shapeCopy).Radius);
        Assert.NotSame(shape, shapeCopy);
        Assert.Equal(3, Assert.IsType<Line>(anythingCopy).Quantity);
        Assert.NotSame(anything, anythingCopy);
        Assert.Equal("Bolt", Assert.IsType<List<Line>>(linesCopy)[0].Product);
        Assert.NotSame(lines[0], linesCopy[0]);

        Order? none = null;
        Assert.Null(Mapper.DeepCopy(none));
        Assert.Equal(5, Mapper.DeepCopy(5));
        Assert.Same("text", Mapper.DeepCopy("text"));
    }

    [Fact]
    public void ANullGivesNullAndAnObjectOfTheClassObjectGivesANewObject()
    {
        object plain = new();

        Assert.Null(Mapper<Order?>.DeepCopy(null));
        Assert.NotSame(plain, Mapper<object>.DeepCopy(plain));
        Assert.Equal(typeof(object), Mapper<object>.DeepCopy(plain).GetType());
    }

    public abstract class Shape
    {
        public string Name = "";
    }

    public sealed class Circle : Shape
    {
        public double Radius;
    }

    public sealed class Drawing
    {
        public Shape? Shape;
        public object? Anything;
        public IEnumerable<int>? Numbers;
        public Shape[] Shapes = [];
    }

    [Fact]
    public void TheClassOfEachCopyIsTheClassAtRunTime()
    {
        Drawing drawing = new()
        {
            Shape = new Circle { Name = "c", Radius = 2 },
            Anything = new Circle { Name = "d", Radius = 3 },
            Numbers = new List<int> { 1, 2 },
            Shapes = new Circle[] { new() { Name = "e" } },
        };

        Drawing copy = Mapper<Drawing>.DeepCopy(drawing);

        Assert.IsType<Circle>(copy.Shape);
        Assert.NotSame(drawing.Shape, copy.Shape);
        Assert.Equal(2, ((Circle)copy.Shape!).Radius);
        Assert.IsType<Circle>(copy.Anything);
        Assert.IsType<List<int>>(copy.Numbers);
        Assert.IsType<Circle[]>(copy.Shapes);
        Assert.NotSame(drawing.Shapes[0], copy.Shapes[0]);
    }

    public struct Pair
    {
        public string Text;
        public List<int> Numbers;
    }

    [Fact]
    public void StructsWithAReferenceAreCopiedWhereTheyLieAndTheirBoxesAreNewBoxes()
    {
        Pair[] pairs = [new Pair { Text = "a", Numbers = [1] }];
        object boxed = new Pair { Text = "b", Numbers = [2] };

        Pair[] copy = Mapper<Pair[]>.DeepCopy(pairs);
        object boxedCopy = Mapper<object>.DeepCopy(boxed);

        Assert.NotSame(pairs[0].Numbers, copy[0].Numbers);
        Assert.Equal([1], copy[0].Numbers);
        Assert.NotSame(boxed, boxedCopy);
        Assert.NotSame(((Pair)boxed).Numbers, ((Pair)boxedCopy).Numbers);
    }

    [Fact]
    public void ArraysKeepTheirClassBoundsAndLength()
    {
        Array bounded = Array.CreateInstance(typeof(string), [2, 3], [1, 5]);
        bounded.SetValue("x", 2, 6);
        int[] numbers = [1, 2, 3];
        int[][] jagged = [[1], [2, 3]];

        Array boundedCopy = Mapper<Array>.DeepCopy(bounded);
        int[] numbersCopy = Mapper<int[]>.DeepCopy(numbers);
        int[][] jaggedCopy = Mapper<int[][]>.DeepCopy(jagged);

        Assert.Equal(2, boundedCopy.Rank);
        Assert.Equal(1, boundedCopy.GetLowerBound(0));
        Assert.Equal(5, boundedCopy.GetLowerBound(1));
        Assert.Equal(3, boundedCopy.GetLength(1));
        Assert.Equal("x", boundedCopy.GetValue(2, 6));
        Assert.NotSame(numbers, numbersCopy);
        Assert.Equal(numbers, numbersCopy);
        Assert.NotSame(jagged[1], jaggedCopy[1]);
        Assert.Equal([2, 3], jaggedCopy[1]);
    }

    [Fact]
    public void TheCycleExampleIsCopiedWithItsCycle()
    {
        Node root = new() { Name = "root" };
        root.Children.Add(new Node { Name = "child", Parent = root });

        Node copy = Mapper<Node>.DeepCopy(root);
        // copy.Children[0].Parent is copy, not root

        Assert.Same(copy, copy.Children[0].Parent);
        Assert.NotSame(root, copy.Children[0].Parent);
        DeepCopyChecker.Check(root, copy);
    }

    [Fact]
    public void ADictionaryAndASetKeepWhatTheyAreSharedWith()
    {
        Line line = new() { Product = "p" };
        Dictionary<string, Line> dictionary = new() { ["a"] = line };
        HashSet<Line> set = [line];
        object[] graph = [dictionary, set, line];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        Assert.Same(copy[2], ((Dictionary<string, Line>)copy[0])["a"]);
        Assert.Same(copy[2], ((HashSet<Line>)copy[1]).Single());
    }

    [Fact]
    public void ABoxOfAValueIsPassedOnAndSoIsEverythingWithNoReferenceInIt()
    {
        List<object> list = [1, 'c', true, 2.5m, new DateTime(2026, 12, 19), new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero), TimeSpan.FromSeconds(1),
            Guid.NewGuid(), DayOfWeek.Friday, IntPtr.Zero, new KeyValuePair<int, long>(1, 2)];
#if NET6_0_OR_GREATER
        list.Add(new DateOnly(2026, 12, 19));
        list.Add(new TimeOnly(1, 2));
#endif
        object[] boxes = [.. list];

        object[] copy = Mapper<object[]>.DeepCopy(boxes);

        for (int i = 0; i < boxes.Length; i++)
        {
            Assert.Same(boxes[i], copy[i]);
        }
    }

    public sealed class Holder
    {
        public string Text = "text";
        public Action? Handler;
        public event EventHandler? Changed;
        public Type Type = typeof(Holder);
        public System.Reflection.MethodInfo? Method = typeof(Holder).GetMethod(nameof(Raise));
        public System.Reflection.Assembly Assembly = typeof(Holder).Assembly;
        public System.Reflection.Module Module = typeof(Holder).Module;
        public WeakReference Weak = new(new object());
        public WeakReference<object> WeakOf = new(new object());
        public Thread? Thread = new(() => { });
        public Task Task = Task.CompletedTask;
        public CancellationTokenSource Cancellation = new();
        public CultureInfo Culture = CultureInfo.InvariantCulture;
        public Encoding Encoding = Encoding.UTF8;
        public StringComparer Strings = StringComparer.OrdinalIgnoreCase;
        public IEqualityComparer<string> Equality = EqualityComparer<string>.Default;
        public IComparer<int> Comparison = Comparer<int>.Default;
        public DBNull Null = DBNull.Value;
        public object Missing = System.Reflection.Missing.Value;
        public AppDomain Domain = AppDomain.CurrentDomain;
        public System.Threading.Timer Timer = new(_ => { });
        public AsyncLocal<int> Local = new();
        public System.Runtime.CompilerServices.ConditionalWeakTable<object, object> Table = new();
#if NET9_0_OR_GREATER
        public Lock Lock = new();
#endif
        public SafeHandleOf Handle = new();

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);

        public void Add(EventHandler handler) => Changed += handler;
    }

    public sealed class SafeHandleOf : Microsoft.Win32.SafeHandles.SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeHandleOf()
            : base(ownsHandle: false)
        {
        }

        protected override bool ReleaseHandle() => true;
    }

    [Fact]
    public void EverythingTheListPassesOnIsThePassedOnObject()
    {
        Holder holder = new() { Handler = () => { } };
        holder.Add((_, _) => { });

        Holder copy = Mapper<Holder>.DeepCopy(holder);

        Assert.NotSame(holder, copy);
        foreach (System.Reflection.FieldInfo field in typeof(Holder).GetFields())
        {
            if (field.FieldType.IsValueType && field.FieldType.IsPrimitive)
            {
                continue;
            }

            Assert.True(ReferenceEquals(field.GetValue(holder), field.GetValue(copy)), field.Name + " is not passed on");
        }

        // The event is a field of its own, with the handlers of the original.
        System.Reflection.FieldInfo changed = typeof(Holder).GetField(nameof(Holder.Changed), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Assert.Same(changed.GetValue(holder), changed.GetValue(copy));
    }

    public sealed class Calls
    {
        public int Count;

        public void Handle(object? sender, EventArgs e) => Count++;
    }

    public sealed class Publisher
    {
        public event EventHandler? Changed;

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);

        public void Subscribe(EventHandler handler) => Changed += handler;
    }

    [Fact]
    public void TheCopyOfAnObjectWithAnEventCallsTheSameHandlersAndTheirObjectIsNotCopied()
    {
        Calls calls = new();
        Publisher publisher = new();
        publisher.Subscribe(calls.Handle);

        Publisher copy = Mapper<Publisher>.DeepCopy(publisher);
        copy.Raise();

        Assert.Equal(1, calls.Count);
    }

    /// <summary>A comparer of its own: it holds state, so each copy has a comparer of its own.</summary>
    public sealed class ByLength : IEqualityComparer<string>
    {
        public int Calls;

        public bool Equals(string? x, string? y) => x?.Length == y?.Length;

        public int GetHashCode(string value) => value.Length;
    }

    [Fact]
    public void TheComparerOfADictionaryGoesThroughTheCopyLikeAnyObject()
    {
        ByLength shared = new();
        Dictionary<string, int> first = new(shared) { ["aa"] = 1 };
        HashSet<string> second = new(shared) { "bb" };
        Dictionary<string, int> third = new(StringComparer.OrdinalIgnoreCase) { ["A"] = 1 };
        object[] all = [first, second, third];

        object[] copy = Mapper<object[]>.DeepCopy(all);

        IEqualityComparer<string> comparer = ((Dictionary<string, int>)copy[0]).Comparer;
        Assert.IsType<ByLength>(comparer);
        Assert.NotSame(shared, comparer);
        Assert.Same(comparer, ((HashSet<string>)copy[1]).Comparer);
        Assert.Same(StringComparer.OrdinalIgnoreCase, ((Dictionary<string, int>)copy[2]).Comparer);
        Assert.True(((Dictionary<string, int>)copy[0]).ContainsKey("zz"));
    }

    [Fact]
    public void ADictionaryWithStringKeysKeepsTheOrderOfTheOriginal()
    {
        Dictionary<string, int> dictionary = [];

        foreach (string name in new[] { "q", "c", "x", "a", "m" })
        {
            dictionary[name] = name[0];
        }

        dictionary.Remove("x");
        dictionary["z"] = 1;

        Dictionary<string, int> copy = Mapper<Dictionary<string, int>>.DeepCopy(dictionary);

        Assert.Equal(dictionary.Keys, copy.Keys);
    }

    [Fact]
    public void TheKeyExampleFindsTheCopiedKey()
    {
        Key key = new() { Id = "a" };
#if NET5_0_OR_GREATER
        Dictionary<Key, string> byKey = new(ReferenceEqualityComparer.Instance) { [key] = "first" };
#else
        Dictionary<Key, string> byKey = new(new IdentityOf<Key>()) { [key] = "first" };
#endif

        Dictionary<Key, string> copy = Mapper<Dictionary<Key, string>>.DeepCopy(byKey);
        Key copiedKey = copy.Keys.Single();
        // copy[copiedKey] is "first"; copiedKey is not key

        Assert.Equal("first", copy[copiedKey]);
        Assert.NotSame(key, copiedKey);
        Assert.Equal("a", copiedKey.Id);
        Assert.False(copy.ContainsKey(key));
    }

#if !NET5_0_OR_GREATER
    private sealed class IdentityOf<T> : IEqualityComparer<T>
        where T : class
    {
        public bool Equals(T? x, T? y) => ReferenceEquals(x, y);

        public int GetHashCode(T value) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
    }
#endif

    [Fact]
    public void EveryOtherCollectionIsCopiedFieldByField()
    {
        Line line = new() { Product = "p" };
        object[] collections =
        [
            new List<Line> { line }, new Queue<Line>([line]), new Stack<Line>([line]), new LinkedList<Line>([line]),
            new SortedDictionary<string, Line> { ["a"] = line }, new SortedSet<int> { 1 },
            new ConcurrentDictionary<string, Line>([new("a", line)]), ImmutableList.Create(line), ImmutableDictionary<string, Line>.Empty.Add("a", line),
        ];

        object[] copy = Mapper<object[]>.DeepCopy(collections);

        DeepCopyChecker.Check(collections, copy);
        Assert.Same(((List<Line>)copy[0])[0], ((Queue<Line>)copy[1]).Peek());
        Assert.NotSame(line, ((List<Line>)copy[0])[0]);
    }

    public class Names : Dictionary<string, Line>
    {
        public int Extra;
    }

    [Fact]
    public void ADictionaryOfYourOwnIsCopiedFieldByFieldAndKeepsItsClass()
    {
        Names names = new() { ["a"] = new Line { Product = "p" }, Extra = 3 };

        Names copy = Mapper<Names>.DeepCopy(names);

        Assert.IsType<Names>(copy);
        Assert.Equal(3, copy.Extra);
        Assert.NotSame(names["a"], copy["a"]);
        Assert.Equal("p", copy["a"].Product);
    }

    // The limit of collections placed by hash.

    /// <summary>An object hashed by its identity.</summary>
    public sealed class Identity
    {
    }

    public sealed class DerivedNames : Dictionary<Identity, string>
    {
    }

    /// <remarks>
    /// Many keys, and most of them lost: a copied key is found where its hash code in the copy leads to the
    /// place the stored one led to, which a collection that compares no hash codes inside a bucket lets
    /// happen once in as many keys as it has buckets.
    /// </remarks>
    [Fact]
    public void CollectionsPlacedByHashLoseTheKeysHashedByIdentityInTheCopy()
    {
        const int Keys = 200;
        Identity[] keys = [.. Enumerable.Range(0, Keys).Select(_ => new Identity())];
        Hashtable table = [];
        ConcurrentDictionary<Identity, string> concurrent = new();
        DerivedNames derived = [];
        ImmutableDictionary<Identity, string> immutable = ImmutableDictionary<Identity, string>.Empty;

        foreach (Identity key in keys)
        {
            table[key] = "a";
            concurrent[key] = "a";
            derived[key] = "a";
            immutable = immutable.Add(key, "a");
        }

        object[] all = [table, concurrent, derived, immutable];

        object[] copy = Mapper<object[]>.DeepCopy(all);

        foreach (Identity key in keys)
        {
            Assert.Equal("a", table[key]);
            Assert.Equal("a", concurrent[key]);
            Assert.Equal("a", derived[key]);
            Assert.Equal("a", immutable[key]);
        }

        foreach (object collection in copy)
        {
            int count = ((ICollection)collection).Count;
            Assert.Equal(Keys, count);
        }

        Hashtable tableCopy = (Hashtable)copy[0];
        Assert.InRange(tableCopy.Keys.Cast<object>().Count(key => tableCopy[key] != null), 0, Keys / 2);

        ConcurrentDictionary<Identity, string> concurrentCopy = (ConcurrentDictionary<Identity, string>)copy[1];
        Assert.InRange(concurrentCopy.Keys.Count(concurrentCopy.ContainsKey), 0, Keys / 2);

        DerivedNames derivedCopy = (DerivedNames)copy[2];
        Assert.InRange(derivedCopy.Keys.Count(derivedCopy.ContainsKey), 0, Keys / 2);

        ImmutableDictionary<Identity, string> immutableCopy = (ImmutableDictionary<Identity, string>)copy[3];
        Assert.InRange(immutableCopy.Keys.Count(immutableCopy.ContainsKey), 0, Keys / 2);
    }

    public sealed class Handles
    {
        public IntPtr Pointer = new(1234);
        public ManualResetEvent Event = new(false);
    }

    [Fact]
    public void AHandleIsANumberAndAHandleObjectIsSharedWithTheOriginal()
    {
        Handles handles = new();

        Handles copy = Mapper<Handles>.DeepCopy(handles);

        Assert.Equal(new IntPtr(1234), copy.Pointer);
        Assert.Same(handles.Event.SafeWaitHandle, copy.Event.SafeWaitHandle);
    }

    public sealed class Owners
    {
        public System.Data.DataTable Table = new();
        public System.Data.DataSet Set = new();
        public System.ComponentModel.Component Component = new();
        public ThreadLocal<List<int>> Local = new(() => [1]);
        public ConcurrentBag<Line> Bag = [new Line { Product = "a" }];
        public TaskCompletionSource<int> Completion = new();
    }

    [Fact]
    public void ComponentsDataTablesAndThreadLocalsArePassedOnAndWhatHoldsThemSharesThem()
    {
        Owners owners = new();
        owners.Table.Columns.Add("Name", typeof(string));
        owners.Table.Rows.Add("a");

        Owners copy = Mapper<Owners>.DeepCopy(owners);
        copy.Table.Rows.Add("b");
        copy.Bag.Add(new Line { Product = "b" });

        Assert.Same(owners.Table, copy.Table);
        Assert.Equal(2, owners.Table.Rows.Count);
        Assert.Same(owners.Set, copy.Set);
        Assert.Same(owners.Component, copy.Component);
        Assert.Same(owners.Local, copy.Local);
        Assert.NotSame(owners.Bag, copy.Bag);
        Assert.Equal(2, owners.Bag.Count);
        Assert.NotSame(owners.Completion, copy.Completion);
        Assert.Same(owners.Completion.Task, copy.Completion.Task);
    }

    [Fact]
    public void AReaderWriterLockCopiedFieldByFieldIsHeldOnTheOriginalToo()
    {
        ReaderWriterLockSlim original = new();

        ReaderWriterLockSlim copy = Mapper<ReaderWriterLockSlim>.DeepCopy(original);
        copy.EnterReadLock();

        try
        {
            Assert.NotSame(original, copy);
            Assert.True(original.IsReadLockHeld);
        }
        finally
        {
            copy.ExitReadLock();
        }
    }

    public interface ICounter
    {
        int Count { get; }

        void Add();
    }

    public struct Counter : ICounter
    {
        public int Count { get; private set; }

        public void Add() => Count++;
    }

    public sealed class CounterHolder
    {
        public ICounter Counter = new Counter();
    }

    [Fact]
    public void ABoxOfAValueWithNoReferenceIsSharedAndChangesThroughAnInterfaceShowInBoth()
    {
        CounterHolder holder = new();

        CounterHolder copy = Mapper<CounterHolder>.DeepCopy(holder);
        copy.Counter.Add();

        Assert.Same(holder.Counter, copy.Counter);
        Assert.Equal(1, holder.Counter.Count);
    }

    public sealed class Twin
    {
        public string Name = "";
    }

    [Fact]
    public void KeysThatAreEqualOnceCopiedAreTheCollectionsArgumentException()
    {
        Twin one = new() { Name = "a" };
        Twin only = new() { Name = "only" };
        Mapper.CopyWith<Twin>(_ => only);
        Dictionary<Twin, int> twins = new() { [one] = 1, [new Twin { Name = "b" }] = 2 };

        Assert.Throws<ArgumentException>(() => Mapper<Dictionary<Twin, int>>.DeepCopy(twins));
    }

    [Fact]
    public void AKeyThatReadsACollectionReachedBeforeItsOwnSeesThatOneEmpty()
    {
        DeepCopyCollectionTests.Counted counted = new();
        counted.Inner[new DeepCopyCollectionTests.Item("x")] = 1;
        Dictionary<DeepCopyCollectionTests.Counted, int> outer = new() { [counted] = 1 };
        object[] graph = [counted.Inner, outer];

        object[] copy = Mapper<object[]>.DeepCopy(graph);

        Dictionary<DeepCopyCollectionTests.Counted, int> outerCopy = (Dictionary<DeepCopyCollectionTests.Counted, int>)copy[1];
        DeepCopyCollectionTests.Counted countedCopy = outerCopy.Keys.Single();
        Assert.Same(copy[0], countedCopy.Inner);
        Assert.Single(countedCopy.Inner);
        Assert.False(outerCopy.ContainsKey(countedCopy));
    }

    public sealed class Marker
    {
        public string Name = "";
    }

    public sealed class MarkerHolder
    {
        public Dictionary<string, Marker> Markers = [];
    }

    [Fact]
    public void ACollectionChangedWhileItIsCopiedMakesTheCopyThrow()
    {
        MarkerHolder holder = new();
        holder.Markers["a"] = new Marker { Name = "a" };
        holder.Markers["b"] = new Marker { Name = "b" };
        Mapper.CopyWith<Marker>(marker =>
        {
            // What another thread changing the graph would do, at a point of the copy.
            holder.Markers["c" + marker.Name] = new Marker { Name = "c" };
            return new Marker { Name = marker.Name };
        });

        Assert.Throws<InvalidOperationException>(() => Mapper<MarkerHolder>.DeepCopy(holder));
    }

    public sealed class WithStatics
    {
        public static List<int> Shared = [1, 2];

        public int Value = 3;
    }

    [Fact]
    public void StaticFieldsAreNotCopied()
    {
        List<int> before = WithStatics.Shared;

        WithStatics copy = Mapper<WithStatics>.DeepCopy(new WithStatics());

        Assert.Equal(3, copy.Value);
        Assert.Same(before, WithStatics.Shared);
    }

    [Fact]
    public void FieldsOnOneAnotherThatHoldReferencesAreRefusedWithTheirNames()
    {
        DeepCopyObjectTests.OverlapHolder holder = new() { Overlapping = new DeepCopyObjectTests.Overlapping { First = new List<int>() } };

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Mapper<DeepCopyObjectTests.OverlapHolder>.DeepCopy(holder));

        Assert.Contains("Overlapping", error.Message);
        Assert.Contains("First", error.Message);
        Assert.Contains("Second", error.Message);
        Assert.Contains("Mapper.ShareOnCopy or Mapper.CopyWith", error.Message);
    }

    // Share and Use.

    [Fact]
    public void ShareAndUseOfThePageAreMadeAndHold()
    {
        Mapper.ShareOnCopy<ILogger>();                                   // a logger held in a field is the same logger in the copy
        Mapper.CopyWith<Connection>(connection => connection.Clone());  // a connection is copied by its own method

        Worker worker = new() { Logger = new FileLogger(), Connection = new Connection { Name = "db", Pending = ["x"] }, Notes = ["n"] };
        Worker copy = Mapper<Worker>.DeepCopy(worker);

        Assert.Same(worker.Logger, copy.Logger);
        Assert.NotSame(worker.Connection, copy.Connection);
        Assert.Equal("db", copy.Connection!.Name);
        Assert.Empty(copy.Connection.Pending);
        Assert.NotSame(worker.Notes, copy.Notes);
    }

    [Fact]
    public void TheReportExampleSharesTheClockAndCopiesTheLines()
    {
        Report report = new() { Title = "t", Lines = [new Line { Product = "p" }] };

        Mapper.ShareOnCopy<Clock>();
        Report copy = Mapper<Report>.DeepCopy(report);
        // copy.Clock is report.Clock; copy.Lines is a list of its own

        Assert.Same(report.Clock, copy.Clock);
        Assert.NotSame(report.Lines, copy.Lines);
        Assert.NotSame(report.Lines[0], copy.Lines[0]);
    }

    public sealed class Casing
    {
        public Hull? Hull;
        public Hull? Other;
    }

    public sealed class Hull
    {
        public List<int> Numbers = [1];
    }

    [Fact]
    public void WhatAUseFunctionReturnsIsTheCopyForEveryReferenceAndItsFieldsAreNotFollowed()
    {
        Hull hull = new();
        List<int> numbers = hull.Numbers;
        int calls = 0;
        Mapper.CopyWith<Hull>(original =>
        {
            calls++;
            return new Hull { Numbers = original.Numbers };
        });

        Casing copy = Mapper<Casing>.DeepCopy(new Casing { Hull = hull, Other = hull });

        Assert.Equal(1, calls);
        Assert.Same(copy.Hull, copy.Other);
        Assert.NotSame(hull, copy.Hull);
        Assert.Same(numbers, copy.Hull!.Numbers);
    }

    public sealed class Nothing
    {
    }

    public sealed class Wrong
    {
    }

    public class Animal
    {
    }

    public sealed class Dog : Animal
    {
    }

    public sealed class AnimalHolder
    {
        public Animal? Animal;
        public Dog? Dog;
    }

    [Fact]
    public void ANullOrAnObjectThePlaceCannotHoldFromAUseFunctionIsAnInvalidOperation()
    {
        Mapper.CopyWith<Nothing>(_ => null!);
        InvalidOperationException nothing = Assert.Throws<InvalidOperationException>(() => Mapper<List<Nothing>>.DeepCopy(new List<Nothing> { new() }));
        Assert.Contains("Nothing", nothing.Message);

        Mapper.CopyWith<Animal>(_ => new Animal());
        AnimalHolder copy = Mapper<AnimalHolder>.DeepCopy(new AnimalHolder { Animal = new Dog() });
        Assert.Equal(typeof(Animal), copy.Animal!.GetType());

        InvalidOperationException wrong = Assert.Throws<InvalidOperationException>(() => Mapper<AnimalHolder>.DeepCopy(new AnimalHolder { Dog = new Dog() }));
        Assert.Contains("Dog", wrong.Message);
        Assert.Contains("Animal", wrong.Message);
    }

    public sealed class Inner
    {
        public List<int> Numbers = [1];
    }

    public sealed class Outer
    {
        public Inner Inner = new();
    }

    [Fact]
    public void AUseFunctionMayCallCopyAndThatIsACopyOfItsOwn()
    {
        Mapper.CopyWith<Outer>(outer => new Outer { Inner = Mapper<Inner>.DeepCopy(outer.Inner) });
        Outer outer = new();

        Outer copy = Mapper<List<Outer>>.DeepCopy(new List<Outer> { outer, outer })[0];

        Assert.NotSame(outer.Inner, copy.Inner);
        Assert.Equal([1], copy.Inner.Numbers);
    }

    public struct Money
    {
        public decimal Amount;
        public string Currency;
    }

    public sealed class Wallet
    {
        public Money Cash;
        public Money? Saved;
        public Money[] Notes = [];
    }

    [Fact]
    public void ForAStructShareLeavesItsValuesAndUseNowPutsThemThroughTheFunction()
    {
        Wallet wallet = new() { Cash = new Money { Amount = 1, Currency = "NOK" }, Saved = new Money { Amount = 2, Currency = "NOK" }, Notes = [new Money { Amount = 3, Currency = "NOK" }] };
        int seen = 0;
        Mapper.CopyWith<Money>(money =>
        {
            seen++;
            return new Money { Amount = money.Amount * 10, Currency = money.Currency };
        });

        Wallet copy = Mapper<Wallet>.DeepCopy(wallet);

        Assert.Equal(3, seen);
        Assert.Equal(10, copy.Cash.Amount);
        Assert.Equal(20, copy.Saved!.Value.Amount);
        Assert.Equal(30, copy.Notes[0].Amount);

        Mapper.ShareOnCopy<Money>();
        seen = 0;
        Wallet shared = Mapper<Wallet>.DeepCopy(wallet);

        Assert.Equal(0, seen);
        Assert.Equal(1, shared.Cash.Amount);
    }

    public interface IGauge
    {
    }

    public class Meter : IGauge
    {
        public List<int> Readings = [];
    }

    public sealed class MeterBoard
    {
        public IGauge? Gauge;
        public Meter? Meter;
    }

    [Fact]
    public void TheRegistrationOfTheClassOrItsNearestBaseWinsOverAnInterfaceAndTheLaterOfTwoWins()
    {
        Mapper.ShareOnCopy<IGauge>();
        Mapper.CopyWith<Meter>(meter => new Meter { Readings = [.. meter.Readings, 99] });
        MeterBoard board = new() { Gauge = new Meter(), Meter = new Meter() };

        MeterBoard copy = Mapper<MeterBoard>.DeepCopy(board);

        // The function for the class wins over the registration for the interface it implements.
        Assert.Equal([99], ((Meter)copy.Gauge!).Readings);
        Assert.NotSame(board.Gauge, copy.Gauge);
        Assert.Equal([99], copy.Meter!.Readings);

        Mapper.ShareOnCopy<Meter>();
        MeterBoard shared = Mapper<MeterBoard>.DeepCopy(board);
        Assert.Same(board.Gauge, shared.Gauge);
        Assert.Same(board.Meter, shared.Meter);

        Mapper.CopyWith<Meter>(meter => new Meter());
        MeterBoard again = Mapper<MeterBoard>.DeepCopy(board);
        Assert.NotSame(board.Meter, again.Meter);
    }

    /// <summary>A comparer of its own: it derives from a class that is passed on, and a function is registered for it.</summary>
    public sealed class Backwards : Comparer<int>
    {
        public int Made;

        public override int Compare(int x, int y) => y.CompareTo(x);
    }

    [Fact]
    public void ARegistrationOverridesTheRulesThatPassAnObjectOn()
    {
        Backwards comparer = new();
        Assert.Same(comparer, Mapper<Backwards>.DeepCopy(comparer));

        Mapper.CopyWith<Backwards>(original => new Backwards { Made = original.Made + 1 });

        Assert.NotSame(comparer, Mapper<Backwards>.DeepCopy(comparer));
        Assert.Equal(1, Mapper<Backwards>.DeepCopy(comparer).Made);
    }

    public sealed class Counted
    {
        public List<int> Numbers = [1];
    }

    [Fact]
    public void ARegistrationHoldsForClassesCopiedBefore()
    {
        Counted counted = new();
        Counted before = Mapper<Counted>.DeepCopy(counted);
        Assert.NotSame(counted.Numbers, before.Numbers);

        Mapper.ShareOnCopy<Counted>();

        Assert.Same(counted, Mapper<Counted>.DeepCopy(counted));
    }
}
