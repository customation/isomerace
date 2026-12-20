using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace IsomerAce.UnitTests;

/// <summary>
/// <c>Mapper&lt;T&gt;.DeepCopy</c> of objects, structs and arrays: field by field, private and read-only state and
/// the fields of base classes included, no code of the copied classes run, and the class of each copy
/// the class of its original at run time.
/// </summary>
public sealed class DeepCopyObjectTests
{
    public class Animal(string name)
    {
        private readonly string _name = name;
        private readonly List<string> _tags = ["animal"];

        public string Name => _name;

        public List<string> Tags => _tags;
    }

    public class Dog(string name, Animal? friend) : Animal(name)
    {
        private readonly Animal? _friend = friend;
        private readonly int[] _scores = [1, 2, 3];

        public Animal? Friend => _friend;

        public int[] Scores => _scores;
    }

    public sealed class Puppy(string name, Animal? friend, Dog mother) : Dog(name, friend)
    {
        private readonly Dog _mother = mother;

        public Dog Mother => _mother;
    }

    /// <summary>Throws from every constructor and setter, so that a copy that runs code of the class fails.</summary>
    public sealed class Guarded
    {
        public static bool Armed;

        private string _text = "";

        public Guarded(string text)
        {
            if (Armed)
            {
                throw new InvalidOperationException("A constructor ran.");
            }

            _text = text;
        }

        public string Text
        {
            get => _text;
            set => throw new InvalidOperationException("A setter ran.");
        }

        public List<Guarded> Children { get; } = [];
    }

    public sealed record Person(string Name, Person? Partner)
    {
        public List<string> Nicknames { get; init; } = [];
    }

    public readonly struct Pair(string name, List<int> values)
    {
        public readonly string Name = name;
        public readonly List<int> Values = values;
    }

    public struct Outer
    {
        public Pair Inner;
        public int Number;
        public object? Anything;
    }

    public sealed class Holder
    {
        public Outer Outer;
        public Outer[]? Outers;
        public Pair? Maybe;
        public Pair? Nothing;
        public (string Text, List<int> List) Tuple;
        public Tuple<string, List<int>>? OldTuple;
        public KeyValuePair<string, List<int>> Entry;
        public object? Boxed;
        public object? BoxedNumber;
        public object? BoxedWithReference;
        public IComparable? Comparable;
    }

    public struct Plain
    {
        public int A;
        public double B;
        public DateTime C;
        public Guid D;
    }

    public struct WithText
    {
        public string Text;
        public int Number;
    }

    public sealed class Values
    {
        public int Int = 1;
        public long Long = 2;
        public double Double = double.NaN;
        public decimal Decimal = 1.5m;
        public bool Bool = true;
        public char Char = 'x';
        public DayOfWeek Enum = DayOfWeek.Friday;
        public DateTime DateTime = new(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        public DateTimeOffset DateTimeOffset = new(2024, 1, 2, 3, 4, 5, TimeSpan.FromHours(2));
        public TimeSpan TimeSpan = TimeSpan.FromMinutes(3);
        public Guid Guid = Guid.NewGuid();
        public nint Native = 42;
        public nuint NativeUnsigned = 43;
        public IntPtr Pointer = new(44);
        public Plain Plain = new() { A = 1, B = 2, C = DateTime.MinValue, D = Guid.Empty };
        public string Text = "text";
#if NET6_0_OR_GREATER
        public DateOnly Date = new(2024, 5, 6);
        public TimeOnly Time = new(7, 8, 9);
#endif
    }

    public sealed class Arrays
    {
        public int[]? Numbers;
        public string[]? Texts;
        public object?[]? Objects;
        public Animal[]? Animals;
        public int[,]? Square;
        public Animal?[,,]? Cube;
        public Animal[][]? Jagged;
        public Array? Bounded;
        public Pair[]? Pairs;
        public Pair[,]? PairSquare;
    }

    public interface IShape
    {
        double Area { get; }
    }

    public sealed class Circle(double radius) : IShape
    {
        public double Radius = radius;
        public List<int> Marks = [1];

        public double Area => Math.PI * Radius * Radius;
    }

    public struct Square(double side) : IShape
    {
        public double Side = side;
        public List<int> Marks = [2];

        public readonly double Area => Side * Side;
    }

    public sealed class Slots
    {
        public IShape? Shape;
        public object? Anything;
        public Animal? Base;
        public IEnumerable<int>? Sequence;
    }

    public sealed class Finalized
    {
        public List<int> Values = [1];

        ~Finalized()
        {
        }
    }

    public sealed class Reflective
    {
        public Type Type = typeof(string);
        public MethodInfo Method = typeof(object).GetMethod(nameof(ToString))!;
        public Assembly Assembly = typeof(object).Assembly;
        public Module Module = typeof(object).Module;
        public ParameterInfo Parameter = typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!.GetParameters()[0];
        public object TypeAsObject = typeof(int);
    }

    public sealed class Eventful
    {
        public event EventHandler? Changed;

        public Func<int, int>? Function;

        public List<int> Values = [];

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public void NullGivesNull()
    {
        Assert.Null(Mapper<Animal?>.DeepCopy(null));
        Assert.Null(Mapper<object?>.DeepCopy(null));
        Assert.Null(Mapper<int?>.DeepCopy(null));
    }

    [Fact]
    public void PrivateAndReadOnlyFieldsAreCopiedAtEveryLevelOfInheritance()
    {
        Dog mother = new("Mother", null);
        Puppy puppy = new("Puppy", new Animal("Cat"), mother);

        Puppy copy = Mapper<Puppy>.DeepCopy(puppy);

        DeepCopyChecker.Check(puppy, copy);
        Assert.Equal("Puppy", copy.Name);
        Assert.NotSame(puppy.Tags, copy.Tags);
        Assert.Equal(["animal"], copy.Tags);
        Assert.NotSame(puppy.Scores, copy.Scores);
        Assert.Equal("Cat", copy.Friend!.Name);
        Assert.NotSame(mother, copy.Mother);
        Assert.Equal("Mother", copy.Mother.Name);
    }

    [Fact]
    public void TheClassOfEachCopyIsTheClassAtRunTime()
    {
        Animal animal = new Dog("Rex", null);
        Slots slots = new() { Base = new Puppy("P", null, new Dog("M", null)), Anything = new Dog("D", null), Shape = new Circle(2) };

        Animal copy = Mapper<Animal>.DeepCopy(animal);
        Slots slotsCopy = Mapper<Slots>.DeepCopy(slots);
        object asObject = Mapper<object>.DeepCopy(new Puppy("O", null, new Dog("M", null)));

        Assert.IsType<Dog>(copy);
        Assert.IsType<Puppy>(slotsCopy.Base);
        Assert.IsType<Dog>(slotsCopy.Anything);
        Assert.IsType<Circle>(slotsCopy.Shape);
        Assert.IsType<Puppy>(asObject);
        DeepCopyChecker.Check(slots, slotsCopy);
    }

    [Fact]
    public void NoConstructorOrSetterRuns()
    {
        Guarded original = new("root");
        original.Children.Add(new Guarded("child"));
        Guarded.Armed = true;

        try
        {
            Guarded copy = Mapper<Guarded>.DeepCopy(original);

            DeepCopyChecker.Check(original, copy);
            Assert.Equal("child", copy.Children[0].Text);
        }
        finally
        {
            Guarded.Armed = false;
        }
    }

    [Fact]
    public void RecordsWithInitOnlyPropertiesAreCopied()
    {
        Person ann = new("Ann", null) { Nicknames = ["A"] };
        Person bob = new("Bob", ann) { Nicknames = ["B", "Bobby"] };

        Person copy = Mapper<Person>.DeepCopy(bob);

        DeepCopyChecker.Check(bob, copy);
        Assert.Equal(bob, copy with { Nicknames = bob.Nicknames, Partner = bob.Partner });
        Assert.NotSame(bob.Partner, copy.Partner);
        Assert.Equal("Ann", copy.Partner!.Name);
    }

    // The type of an anonymous object cannot be written, so the call goes through a method that infers it.
    private static T CopyOf<T>(T value) => Mapper<T>.DeepCopy(value);

    [Fact]
    public void AnonymousTypesAndTuplesAreCopied()
    {
        var anonymous = new { Name = "a", List = new List<int> { 1, 2 }, Nested = new { Values = new[] { 3 } } };
        Tuple<string, List<int>> tuple = Tuple.Create("t", new List<int> { 4 });
        (string Text, List<int> List, Animal Animal) valueTuple = ("v", [5], new Animal("x"));

        var anonymousCopy = CopyOf(anonymous);
        Tuple<string, List<int>> tupleCopy = Mapper<Tuple<string, List<int>>>.DeepCopy(tuple);
        (string Text, List<int> List, Animal Animal) valueTupleCopy = Mapper<(string Text, List<int> List, Animal Animal)>.DeepCopy(valueTuple);

        DeepCopyChecker.Check(anonymous, anonymousCopy);
        DeepCopyChecker.Check(tuple, tupleCopy);
        DeepCopyChecker.Check(valueTuple, valueTupleCopy);
        Assert.NotSame(anonymous.List, anonymousCopy.List);
        Assert.NotSame(anonymous.Nested.Values, anonymousCopy.Nested.Values);
        Assert.NotSame(tuple.Item2, tupleCopy.Item2);
        Assert.NotSame(valueTuple.List, valueTupleCopy.List);
        Assert.NotSame(valueTuple.Animal, valueTupleCopy.Animal);
        Assert.Equal("v", valueTupleCopy.Text);
    }

    [Fact]
    public void StructsWithReferencesAreCompletedWhereTheyLie()
    {
        List<int> shared = [1, 2];
        Holder holder = new()
        {
            Outer = new Outer { Inner = new Pair("in", shared), Number = 7, Anything = new Animal("any") },
            Outers = [new Outer { Inner = new Pair("a", shared) }, new Outer { Inner = new Pair("b", [3]), Anything = new Pair("boxed", shared) }],
            Maybe = new Pair("maybe", shared),
            Tuple = ("t", shared),
            OldTuple = Tuple.Create("o", shared),
            Entry = new KeyValuePair<string, List<int>>("e", shared),
            Boxed = new Pair("box", [9]),
            BoxedNumber = 12,
            BoxedWithReference = new WithText { Text = "w", Number = 1 },
            Comparable = 5,
        };

        Holder copy = Mapper<Holder>.DeepCopy(holder);

        DeepCopyChecker.Check(holder, copy);
        Assert.NotSame(shared, copy.Outer.Inner.Values);
        Assert.Same(copy.Outer.Inner.Values, copy.Outers![0].Inner.Values);
        Assert.Same(copy.Outer.Inner.Values, ((Pair)copy.Outers[1].Anything!).Values);
        Assert.Same(copy.Outer.Inner.Values, copy.Maybe!.Value.Values);
        Assert.Same(copy.Outer.Inner.Values, copy.Tuple.List);
        Assert.Same(copy.Outer.Inner.Values, copy.OldTuple!.Item2);
        Assert.Same(copy.Outer.Inner.Values, copy.Entry.Value);
        Assert.Null(copy.Nothing);
        Assert.NotSame(holder.Boxed, copy.Boxed);
        Assert.Same(holder.BoxedNumber, copy.BoxedNumber);
        Assert.Same(holder.Comparable, copy.Comparable);
        Assert.NotSame(holder.BoxedWithReference, copy.BoxedWithReference);
    }

    [Fact]
    public void AStructAtTheRootIsCopied()
    {
        Pair pair = new("p", [1, 2]);

        Pair copy = Mapper<Pair>.DeepCopy(pair);
        Pair? nullable = Mapper<Pair?>.DeepCopy(pair);

        Assert.NotSame(pair.Values, copy.Values);
        Assert.Equal([1, 2], copy.Values);
        Assert.NotSame(pair.Values, nullable!.Value.Values);
        Assert.Equal(5, Mapper<int>.DeepCopy(5));
        Assert.Equal(new Plain { A = 1 }, Mapper<Plain>.DeepCopy(new Plain { A = 1 }));
    }

    [Fact]
    public void ValuesWithNoReferenceAreCopiedAsTheyAre()
    {
        Values values = new();

        Values copy = Mapper<Values>.DeepCopy(values);

        DeepCopyChecker.Check(values, copy);
        Assert.Same(values.Text, copy.Text);
        Assert.True(double.IsNaN(copy.Double));
        Assert.Equal(values.Guid, copy.Guid);
        Assert.Equal(values.DateTimeOffset, copy.DateTimeOffset);
        Assert.Equal((nint)42, copy.Native);
    }

    [Fact]
    public void ArraysOfEveryRankAreCopied()
    {
        Animal shared = new("shared");
        Arrays arrays = new()
        {
            Numbers = [1, 2, 3],
            Texts = ["a", "b"],
            Objects = ["text", 1, shared, new[] { "x" }, null],
            Animals = new Dog[] { new("d", shared) },
            Square = new[,] { { 1, 2 }, { 3, 4 } },
            Cube = new Animal?[2, 2, 2],
            Jagged = [[shared], [new Animal("j")]],
            Pairs = [new Pair("p", [1])],
            PairSquare = new Pair[2, 1],
        };
        arrays.PairSquare[1, 0] = new Pair("q", arrays.Pairs[0].Values);
        arrays.Cube[1, 0, 1] = shared;
        arrays.Cube[0, 1, 0] = new Dog("c", null);

        Arrays copy = Mapper<Arrays>.DeepCopy(arrays);

        DeepCopyChecker.Check(arrays, copy);
        Assert.IsType<Dog[]>(copy.Animals);
        Assert.IsType<string[]>(copy.Objects![3]);
        Assert.Same(copy.Objects[2], copy.Cube![1, 0, 1]);
        Assert.Same(copy.Objects[2], copy.Jagged![0][0]);
        Assert.Same(copy.Objects[2], ((Dog)copy.Animals![0]).Friend);
        Assert.Equal(4, copy.Square![1, 1]);
        Assert.Same(copy.Pairs![0].Values, copy.PairSquare![1, 0].Values);
        Assert.NotSame(arrays.Pairs[0].Values, copy.PairSquare[1, 0].Values);
    }

    [Fact]
    public void ArraysWithLowerBoundsOtherThanZeroAreCopied()
    {
        Array vector = Array.CreateInstance(typeof(Animal), [3], [5]);
        vector.SetValue(new Animal("five"), 5);
        vector.SetValue(new Animal("seven"), 7);
        Array matrix = Array.CreateInstance(typeof(object), [2, 3], [-1, 10]);
        matrix.SetValue(new Animal("m"), -1, 12);
        matrix.SetValue(vector, 0, 10);
        Arrays arrays = new() { Bounded = matrix };

        Arrays copy = Mapper<Arrays>.DeepCopy(arrays);
        Array vectorCopy = Mapper<Array>.DeepCopy(vector);

        DeepCopyChecker.Check(arrays, copy);
        DeepCopyChecker.Check(vector, vectorCopy);
        Assert.Equal(vector.GetType(), vectorCopy.GetType());
        Assert.Equal(5, vectorCopy.GetLowerBound(0));
        Assert.Equal("seven", ((Animal)vectorCopy.GetValue(7)!).Name);
    }

    [Fact]
    public void EmptyArraysWhoseLowerBoundIsTheLeastIntegerAreCopied()
    {
        Array vector = Array.CreateInstance(typeof(object), [0], [int.MinValue]);
        Array matrix = Array.CreateInstance(typeof(Animal), [0, 2], [int.MinValue, 3]);

        Array vectorCopy = Mapper<Array>.DeepCopy(vector);
        Array matrixCopy = Mapper<Array>.DeepCopy(matrix);

        Assert.NotSame(vector, vectorCopy);
        Assert.Equal(vector.GetType(), vectorCopy.GetType());
        Assert.Equal(int.MinValue, vectorCopy.GetLowerBound(0));
        Assert.Empty(vectorCopy);
        Assert.Equal(matrix.GetType(), matrixCopy.GetType());
        Assert.Equal(int.MinValue, matrixCopy.GetLowerBound(0));
        Assert.Equal(2, matrixCopy.GetLength(1));
    }

    [Fact]
    public void ArraysOfValuesAreNewArraysWithTheSameElements()
    {
        int[] numbers = [1, 2, 3];
        Plain[] plains = [new() { A = 1 }, new() { A = 2 }];
        WithText[] texts = [new() { Text = "a" }];
        byte[] empty = [];

        int[] numbersCopy = Mapper<int[]>.DeepCopy(numbers);
        Plain[] plainsCopy = Mapper<Plain[]>.DeepCopy(plains);
        WithText[] textsCopy = Mapper<WithText[]>.DeepCopy(texts);
        byte[] emptyCopy = Mapper<byte[]>.DeepCopy(empty);

        Assert.NotSame(numbers, numbersCopy);
        Assert.Equal(numbers, numbersCopy);
        Assert.NotSame(plains, plainsCopy);
        Assert.Equal(plains, plainsCopy);
        Assert.Same(texts[0].Text, textsCopy[0].Text);
        Assert.NotSame(empty, emptyCopy);
        Assert.Empty(emptyCopy);
    }

    [Fact]
    public void ACovariantArrayKeepsItsClass()
    {
        object[] objects = new string[] { "a", "b" };
        Animal[] animals = new Dog[] { new("d", null) };

        object[] objectsCopy = Mapper<object[]>.DeepCopy(objects);
        Animal[] animalsCopy = Mapper<Animal[]>.DeepCopy(animals);

        Assert.IsType<string[]>(objectsCopy);
        Assert.IsType<Dog[]>(animalsCopy);
        Assert.NotSame(objects, objectsCopy);
        DeepCopyChecker.Check(animals, animalsCopy);
    }

    [Fact]
    public void ASlotOfAnInterfaceOrOfObjectHoldsEachKind()
    {
        List<int> list = [1];

        foreach (object item in new object[]
        {
            new Circle(1), new Square(2), 3, "text", list, new[] { 1, 2 }, new Dictionary<string, int> { ["a"] = 1 },
            new HashSet<Animal> { new("h") }, new Pair("p", list), new Animal("a"), new object(), typeof(int), (Action)(() => { }),
        })
        {
            Slots slots = new() { Anything = item, Shape = item as IShape, Sequence = item as IEnumerable<int> };

            Slots copy = Mapper<Slots>.DeepCopy(slots);

            DeepCopyChecker.Check(slots, copy);
            Assert.Equal(item.GetType(), copy.Anything!.GetType());
        }
    }

    [Fact]
    public void AnObjectOfClassObjectIsANewObject()
    {
        object gate = new();
        object[] both = [gate, gate];

        object[] copy = Mapper<object[]>.DeepCopy(both);

        Assert.NotSame(gate, copy[0]);
        Assert.Same(copy[0], copy[1]);
        Assert.Equal(typeof(object), copy[0].GetType());
    }

    [Fact]
    public void StringsArePassedOn()
    {
        string text = new('x', 3);
        Animal animal = new(text);

        Animal copy = Mapper<Animal>.DeepCopy(animal);

        Assert.Same(text, copy.Name);
        Assert.Same(text, Mapper<string>.DeepCopy(text));
    }

    [Fact]
    public void DelegatesAndEventsArePassedOn()
    {
        int raised = 0;
        Eventful eventful = new() { Function = x => x + 1 };
        eventful.Changed += (_, _) => raised++;

        Eventful copy = Mapper<Eventful>.DeepCopy(eventful);

        DeepCopyChecker.Check(eventful, copy);
        Assert.Same(eventful.Function, copy.Function);
        copy.Raise();
        Assert.Equal(1, raised);
    }

    [Fact]
    public void ReflectionObjectsArePassedOn()
    {
        Reflective reflective = new();

        Reflective copy = Mapper<Reflective>.DeepCopy(reflective);

        DeepCopyChecker.Check(reflective, copy);
        Assert.Same(typeof(string), copy.Type);
        Assert.Same(reflective.Method, copy.Method);
        Assert.Same(typeof(int), copy.TypeAsObject);
    }

    [Fact]
    public void AnObjectWithAFinalizerIsPassedOn()
    {
        Finalized finalized = new();
        object[] holder = [finalized];

        object[] copy = Mapper<object[]>.DeepCopy(holder);

        Assert.Same(finalized, copy[0]);
        Assert.Same(finalized, Mapper<Finalized>.DeepCopy(finalized));
    }

    [Fact]
    public void HandlesThreadsAndTimersArePassedOn()
    {
        using SafeFileHandle handle = new(IntPtr.Zero, ownsHandle: false);
        using System.Threading.Timer timer = new(_ => { });
        WeakReference weak = new(new object());
        WeakReference<object> typedWeak = new(new object());
        Thread thread = Thread.CurrentThread;
        using CancellationTokenSource cancellation = new();
        Task task = Task.CompletedTask;
        object[] things =
        [
            handle, timer, weak, typedWeak, thread, cancellation, task, Task.FromResult(1),
            System.Globalization.CultureInfo.InvariantCulture, System.Text.Encoding.UTF8, StringComparer.OrdinalIgnoreCase,
            EqualityComparer<string>.Default, Comparer<int>.Default, DBNull.Value, Type.Missing, AppDomain.CurrentDomain,
            new AsyncLocal<int>(), new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(),
        ];

        object[] copy = Mapper<object[]>.DeepCopy(things);

        Assert.NotSame(things, copy);

        for (int i = 0; i < things.Length; i++)
        {
            Assert.Same(things[i], copy[i]);
        }
    }

    [Fact]
    public void APointerIsCopiedAsANumber()
    {
        Type type = PointerHolder();
        object holder = Activator.CreateInstance(type)!;
        type.GetField("Address")!.SetValue(holder, new IntPtr(1234));
        type.GetField("Values")!.SetValue(holder, new List<int> { 1 });
        MethodInfo read = type.GetMethod("Read")!;

        object copy = Mapper<object>.DeepCopy(holder);

        Assert.Equal(new IntPtr(1234), read.Invoke(copy, null));
        Assert.NotSame(type.GetField("Values")!.GetValue(holder), type.GetField("Values")!.GetValue(copy));
    }

    /// <summary>A class with an <c>int*</c> field and a method that reads it as a number, made at run time.</summary>
    private static Type PointerHolder()
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("DeepCopyPointers"), AssemblyBuilderAccess.Run);
        TypeBuilder builder = assembly.DefineDynamicModule("DeepCopyPointers").DefineType("PointerHolder", TypeAttributes.Public | TypeAttributes.Sealed);
        FieldBuilder address = builder.DefineField("Address", typeof(int).MakePointerType(), FieldAttributes.Public);
        builder.DefineField("Values", typeof(List<int>), FieldAttributes.Public);
        MethodBuilder read = builder.DefineMethod("Read", MethodAttributes.Public, typeof(IntPtr), Type.EmptyTypes);
        ILGenerator il = read.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, address);
        il.Emit(OpCodes.Conv_I);
        il.Emit(OpCodes.Ret);
        builder.DefineDefaultConstructor(MethodAttributes.Public);
        return builder.CreateTypeInfo()!.AsType();
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct Overlapping
    {
        [FieldOffset(0)]
        public object? First;

        [FieldOffset(0)]
        public object? Second;
    }

    public sealed class OverlapHolder
    {
        public Overlapping Overlapping;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct OverlappingNumbers
    {
        [FieldOffset(0)]
        public long Whole;

        [FieldOffset(0)]
        public int Low;

        [FieldOffset(8)]
        public List<int>? Values;
    }

    [Fact]
    public void FieldsThatLieOnOneAnotherAreRefusedInADictionaryAsInAField()
    {
        Dictionary<int, Overlapping> values = new() { [1] = new Overlapping { First = new List<int>() } };
        HashSet<Overlapping> items = [new Overlapping { First = new List<int>() }];

        NotSupportedException valuesError = Assert.Throws<NotSupportedException>(() => Mapper<Dictionary<int, Overlapping>>.DeepCopy(values));
        NotSupportedException itemsError = Assert.Throws<NotSupportedException>(() => Mapper<HashSet<Overlapping>>.DeepCopy(items));

        Assert.Contains("Overlapping", valuesError.Message);
        Assert.Contains("First", valuesError.Message);
        Assert.Contains("Mapper.ShareOnCopy", itemsError.Message);
    }

    [Fact]
    public void FieldsThatLieOnOneAnotherAreRefusedWhereTheyHoldReferences()
    {
        OverlapHolder holder = new() { Overlapping = new Overlapping { First = new List<int>() } };
        OverlappingNumbers numbers = new() { Whole = 1L << 40 | 5, Values = [1] };

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Mapper<OverlapHolder>.DeepCopy(holder));
        OverlappingNumbers copy = Mapper<OverlappingNumbers>.DeepCopy(numbers);

        Assert.Contains("Overlapping", error.Message);
        Assert.Contains("First", error.Message);
        Assert.Contains("Mapper.ShareOnCopy", error.Message);
        Assert.Equal(numbers.Whole, copy.Whole);
        Assert.NotSame(numbers.Values, copy.Values);
    }
#if NET8_0_OR_GREATER

    [System.Runtime.CompilerServices.InlineArray(3)]
    public struct ThreeLists
    {
        private List<int> _first;
    }

    public sealed class InlineHolder
    {
        public ThreeLists Lists;
    }

    [Fact]
    public void EveryElementOfAnInlineArrayIsCopied()
    {
        InlineHolder holder = new();
        holder.Lists[0] = [1];
        holder.Lists[1] = holder.Lists[0];
        holder.Lists[2] = [3];

        InlineHolder copy = Mapper<InlineHolder>.DeepCopy(holder);

        Assert.NotSame(holder.Lists[0], copy.Lists[0]);
        Assert.Same(copy.Lists[0], copy.Lists[1]);
        Assert.NotSame(holder.Lists[2], copy.Lists[2]);
        Assert.Equal([3], copy.Lists[2]);
    }
#endif
}
