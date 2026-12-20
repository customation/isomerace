namespace IsomerAce.UnitTests;

/// <summary>
/// <c>Mapper.ShareOnCopy</c> and <c>Mapper.CopyWith</c>. Registrations are global, so each test registers classes of
/// its own that no other test copies.
/// </summary>
public sealed class DeepCopyRegistrationTests
{
    public interface IService
    {
        string Name { get; }
    }

    public class Logger
    {
        public List<string> Lines = [];
    }

    public sealed class FileLogger : Logger
    {
        public string Path = "log.txt";
    }

    public sealed class Service : IService
    {
        public List<int> State = [];

        public string Name => "service";
    }

    public sealed class Consumer
    {
        public Logger? Logger;
        public FileLogger? FileLogger;
        public IService? Service;
        public object? Anything;
        public List<int> Own = [];
    }

    [Fact]
    public void SharedClassesTheirDerivedClassesAndImplementationsArePassedOn()
    {
        Mapper.ShareOnCopy<Logger>();
        Mapper.ShareOnCopy<IService>();
        Consumer consumer = new() { Logger = new FileLogger(), FileLogger = new FileLogger(), Service = new Service(), Anything = new Service() };

        Consumer copy = Mapper<Consumer>.DeepCopy(consumer);

        Assert.Same(consumer.Logger, copy.Logger);
        Assert.Same(consumer.FileLogger, copy.FileLogger);
        Assert.Same(consumer.Service, copy.Service);
        Assert.Same(consumer.Anything, copy.Anything);
        Assert.NotSame(consumer.Own, copy.Own);
        DeepCopyChecker.Check(consumer, copy, item => item is Logger or IService);
    }

    public class Money(decimal amount)
    {
        public decimal Amount = amount;
        public List<string> History = [];
        public bool Made;
    }

    public sealed class Euros(decimal amount) : Money(amount);

    public sealed class Wallet
    {
        public Money? First;
        public Money? Second;
        public Euros? Euros;
        public object? Any;
    }

    [Fact]
    public void AFunctionCopiesItsClassAndTheDerivedOnesOnceForEachObject()
    {
        int calls = 0;
        Mapper.CopyWith<Money>(money =>
        {
            calls++;
            return money is Euros ? new Euros(money.Amount) { Made = true } : new Money(money.Amount) { Made = true };
        });
        Money money = new(5);
        Wallet wallet = new() { First = money, Second = money, Euros = new Euros(7), Any = money };

        Wallet copy = Mapper<Wallet>.DeepCopy(wallet);

        Assert.Equal(2, calls);
        Assert.True(copy.First!.Made);
        Assert.Same(copy.First, copy.Second);
        Assert.Same(copy.First, copy.Any);
        Assert.IsType<Euros>(copy.Euros);
        Assert.True(copy.Euros!.Made);
        Assert.Equal(7, copy.Euros.Amount);
        Assert.Empty(copy.First.History);
        Assert.True(Mapper<Money>.DeepCopy(money).Made);
    }

    public sealed class LateShared
    {
        public List<int> Values = [1];
    }

    public sealed class LateHolder
    {
        public LateShared? Shared;
        public object? Any;
    }

    [Fact]
    public void ARegistrationHoldsForClassesCopiedBefore()
    {
        LateHolder holder = new() { Shared = new LateShared() };
        holder.Any = holder.Shared;

        LateHolder before = Mapper<LateHolder>.DeepCopy(holder);
        Mapper.ShareOnCopy<LateShared>();
        LateHolder after = Mapper<LateHolder>.DeepCopy(holder);
        Mapper.CopyWith<LateShared>(_ => new LateShared { Values = [2] });
        LateHolder used = Mapper<LateHolder>.DeepCopy(holder);

        Assert.NotSame(holder.Shared, before.Shared);
        Assert.Same(holder.Shared, after.Shared);
        Assert.Same(holder.Shared, after.Any);
        Assert.Equal([2], used.Shared!.Values);
        Assert.Same(used.Shared, used.Any);
    }

    public sealed class Toggled
    {
        public int Version;
    }

    [Fact]
    public void ShareAndUseReplaceEachOtherAndTheLaterWins()
    {
        Toggled toggled = new();

        Mapper.CopyWith<Toggled>(_ => new Toggled { Version = 1 });
        Assert.Equal(1, Mapper<Toggled>.DeepCopy(toggled).Version);
        Mapper.CopyWith<Toggled>(_ => new Toggled { Version = 2 });
        Assert.Equal(2, Mapper<Toggled>.DeepCopy(toggled).Version);
        Mapper.ShareOnCopy<Toggled>();
        Assert.Same(toggled, Mapper<Toggled>.DeepCopy(toggled));
        Mapper.CopyWith<Toggled>(_ => new Toggled { Version = 3 });
        Assert.Equal(3, Mapper<Toggled>.DeepCopy(toggled).Version);
    }

    public class Animal
    {
        public string Kind = "animal";
    }

    public sealed class Cat : Animal;

    public interface IPet;

    public sealed class Kitten : Animal, IPet;

    [Fact]
    public void TheRegistrationOfTheNearestClassWins()
    {
        Mapper.CopyWith<Animal>(_ => new Animal { Kind = "used" });
        Mapper.ShareOnCopy<Cat>();
        Mapper.ShareOnCopy<IPet>();
        Cat cat = new();
        Kitten kitten = new();

        Assert.Same(cat, Mapper<Cat>.DeepCopy(cat));
        Assert.Equal("used", Mapper<Animal>.DeepCopy(new Animal()).Kind);
        Assert.Throws<InvalidOperationException>(() => Mapper<Kitten>.DeepCopy(kitten));
    }

    public sealed class Nothing
    {
        public int Value;
    }

    public sealed class NothingHolder
    {
        public List<int> Before = [];
        public Nothing? Nothing;
    }

    [Fact]
    public void AFunctionThatGivesNullIsRefusedByName()
    {
        Mapper.CopyWith<Nothing>(_ => null!);
        NothingHolder holder = new() { Nothing = new Nothing() };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<NothingHolder>.DeepCopy(holder));

        Assert.Contains("Mapper.CopyWith<Nothing>", error.Message);
        Assert.Contains("null", error.Message);
        Assert.NotSame(holder.Before, Mapper<NothingHolder>.DeepCopy(new NothingHolder()).Before);
    }

    public class Wrong
    {
        public int Value;
    }

    public sealed class WrongDerived : Wrong;

    public sealed class WrongHolder
    {
        public WrongDerived? Derived;
    }

    [Fact]
    public void AFunctionThatGivesAnotherClassIsRefused()
    {
        Mapper.CopyWith<Wrong>(_ => new Wrong());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<WrongHolder>.DeepCopy(new WrongHolder { Derived = new WrongDerived() }));

        Assert.Contains("WrongDerived", error.Message);
    }

    public interface IFitShape
    {
        int Size { get; }
    }

    public sealed class FitSquare : IFitShape
    {
        public int Size { get; set; } = 2;
    }

    public sealed class FitCircle : IFitShape
    {
        public int Size { get; set; } = 3;
    }

    public sealed class FitShapes
    {
        public IFitShape? Shape;
        public object? Any;
        public IFitShape[]? Array;
        public object[,]? Square;
        public List<IFitShape> List = [];
        public Dictionary<int, IFitShape> ByNumber = [];
    }

    public sealed class FitSquares
    {
        public FitSquare? Square;
    }

    [Fact]
    public void AFunctionMayGiveAnotherClassWhereverThePlaceCanHoldIt()
    {
        Mapper.CopyWith<IFitShape>(_ => new FitCircle());
        FitSquare square = new();
        FitShapes shapes = new() { Shape = square, Any = square, Array = [square], Square = new object[1, 1] };
        shapes.Square[0, 0] = square;
        shapes.List.Add(square);
        shapes.ByNumber[1] = square;

        FitShapes copy = Mapper<FitShapes>.DeepCopy(shapes);
        IFitShape root = Mapper<IFitShape>.DeepCopy(square);

        Assert.IsType<FitCircle>(copy.Shape);
        Assert.Same(copy.Shape, copy.Any);
        Assert.Same(copy.Shape, copy.Array![0]);
        Assert.Same(copy.Shape, copy.Square![0, 0]);
        Assert.Same(copy.Shape, copy.List[0]);
        Assert.Same(copy.Shape, copy.ByNumber[1]);
        Assert.IsType<FitCircle>(root);
    }

    [Fact]
    public void AFunctionThatGivesAClassThePlaceCannotHoldIsRefusedThere()
    {
        Mapper.CopyWith<IFitShape>(_ => new FitCircle());
        FitSquare square = new();

        InvalidOperationException field = Assert.Throws<InvalidOperationException>(() => Mapper<FitSquares>.DeepCopy(new FitSquares { Square = square }));
        InvalidOperationException array = Assert.Throws<InvalidOperationException>(() => Mapper<FitSquare[]>.DeepCopy(new FitSquare[] { square }));
        InvalidOperationException value = Assert.Throws<InvalidOperationException>(() => Mapper<Dictionary<int, FitSquare>>.DeepCopy(new Dictionary<int, FitSquare> { [1] = square }));
        InvalidOperationException root = Assert.Throws<InvalidOperationException>(() => Mapper<FitSquare>.DeepCopy(square));

        foreach (InvalidOperationException error in new[] { field, array, value, root })
        {
            Assert.Contains("FitSquare", error.Message);
            Assert.Contains("FitCircle", error.Message);
            Assert.Contains("Mapper.CopyWith", error.Message);
        }
    }

    public class FitBase
    {
        public int Value;
    }

    public sealed class FitDerived : FitBase
    {
        public List<int> More = [];
    }

    public sealed class FitHolder
    {
        public FitBase? Item;
    }

    [Fact]
    public void AFunctionForABaseClassMayGiveTheBaseClassForADerivedOne()
    {
        Mapper.CopyWith<FitBase>(item => new FitBase { Value = item.Value + 1 });

        FitHolder copy = Mapper<FitHolder>.DeepCopy(new FitHolder { Item = new FitDerived { Value = 4 } });

        Assert.Equal(typeof(FitBase), copy.Item!.GetType());
        Assert.Equal(5, copy.Item.Value);
    }

    public sealed class Failing
    {
        public int Value;
    }

    public sealed class FailingHolder
    {
        public List<string> Texts = ["a"];
        public Failing? Failing;
    }

    [Fact]
    public void AFunctionThatThrowsLeavesTheNextCopyWorking()
    {
        Mapper.CopyWith<Failing>(_ => throw new FormatException("broken"));
        FailingHolder holder = new() { Failing = new Failing() };

        FormatException error = Assert.Throws<FormatException>(() => Mapper<FailingHolder>.DeepCopy(holder));
        FailingHolder next = Mapper<FailingHolder>.DeepCopy(new FailingHolder());

        Assert.Equal("broken", error.Message);
        Assert.Equal(["a"], next.Texts);
        DeepCopyRetentionTests.AssertTheTableIsEmpty();
    }

    public sealed class Inner
    {
        public List<int> Values = [];
    }

    public sealed class Outer
    {
        public Inner? First;
        public Inner? Second;
        public List<int>? Shared;
    }

    [Fact]
    public void AFunctionThatCopiesMakesACopyOfItsOwn()
    {
        Mapper.CopyWith<Inner>(inner => new Inner { Values = Mapper<List<int>>.DeepCopy(inner.Values) });
        List<int> shared = [1, 2];
        Inner inner = new() { Values = shared };
        Outer outer = new() { First = inner, Second = inner, Shared = shared };

        Outer copy = Mapper<Outer>.DeepCopy(outer);

        Assert.Same(copy.First, copy.Second);
        Assert.NotSame(shared, copy.Shared);
        Assert.NotSame(shared, copy.First!.Values);
        Assert.NotSame(copy.Shared, copy.First.Values);
        Assert.Equal([1, 2], copy.First.Values);
    }

    public struct Stamp(string text)
    {
        public string Text = text;
        public List<int> Marks = [];
    }

    public struct Badge
    {
        public List<int> Marks;
    }

    public sealed class Stamped
    {
        public Stamp Stamp;
        public Stamp? Maybe;
        public Stamp? None;
        public Stamp[]? Stamps;
        public object? Boxed;
        public Badge Badge;
        public Dictionary<string, Stamp>? ByName;
    }

    [Fact]
    public void AFunctionForAStructIsUsedWhereverItsValuesLieAndAStructCanBeShared()
    {
        int calls = 0;
        Mapper.CopyWith<Stamp>(stamp =>
        {
            calls++;
            return new Stamp(stamp.Text + "!");
        });
        Mapper.ShareOnCopy<Badge>();
        Stamped stamped = new()
        {
            Stamp = new Stamp("a"),
            Maybe = new Stamp("b"),
            Stamps = [new Stamp("c")],
            Boxed = new Stamp("d"),
            Badge = new Badge { Marks = [1] },
            ByName = new Dictionary<string, Stamp> { ["e"] = new Stamp("e") },
        };

        Stamped copy = Mapper<Stamped>.DeepCopy(stamped);

        Assert.Equal("a!", copy.Stamp.Text);
        Assert.Equal("b!", copy.Maybe!.Value.Text);
        Assert.Null(copy.None);
        Assert.Equal("c!", copy.Stamps![0].Text);
        Assert.Equal("d!", ((Stamp)copy.Boxed!).Text);
        Assert.Equal("e!", copy.ByName!["e"].Text);
        Assert.Equal(5, calls);
        Assert.Same(stamped.Badge.Marks, copy.Badge.Marks);
    }
}
