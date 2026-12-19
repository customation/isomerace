namespace IsomerAce.UnitTests;

/// <summary>
/// Functions that get a value for the call besides the source: <c>Set</c> with a
/// value, a conversion with a value, and <c>With</c> on the mappers.
/// </summary>
public sealed class ValueForTheCallTests
{
    public sealed record Lookups(IReadOnlyDictionary<string, string> Titles, IReadOnlyDictionary<string, int> Ranks);

    public sealed class Step
    {
        public string Id { get; set; } = "";
    }

    public sealed class StepModel
    {
        public string Id { get; set; } = "";

        public string? Title { get; set; }
    }

    public sealed class Activity
    {
        public string Id { get; set; } = "";
    }

    public sealed record ActivityModel(string Id, int Rank);

    public sealed class Blueprint
    {
        public string Name { get; set; } = "";

        public Step? First { get; set; }

        public List<Step> Steps { get; set; } = [];

        public Dictionary<string, Step> ByKey { get; set; } = [];

        public Activity? Lead { get; set; }

        public List<Activity> Activities { get; set; } = [];

        public Dictionary<string, Activity> ActivityByKey { get; set; } = [];
    }

    public sealed class BlueprintModel
    {
        public string Name { get; set; } = "";

        public StepModel? First { get; set; }

        public List<StepModel> Steps { get; set; } = [];

        public Dictionary<string, StepModel> ByKey { get; set; } = [];

        public ActivityModel? Lead { get; set; }

        public List<ActivityModel> Activities { get; set; } = [];

        public Dictionary<string, ActivityModel> ActivityByKey { get; set; } = [];
    }

    static ValueForTheCallTests()
    {
        Mapper<Step, StepModel>.Configure(map => map
            .Set(model => model.Title, (Step step, Lookups lookups) => lookups.Titles[step.Id]));

        Mapper<Reading, ReadingModel>.Configure(map => map
            .Set(model => model.Tenant, (Reading _, Tenant tenant) => tenant.Name));

        MapperConversions.Add<Activity, Lookups, ActivityModel>(
            (activity, lookups) => new ActivityModel(activity.Id, lookups.Ranks[activity.Id]));
    }

    private static Lookups MakeLookups(string prefix)
        => new(
            new Dictionary<string, string> { ["s1"] = prefix + "one", ["s2"] = prefix + "two" },
            new Dictionary<string, int> { ["a1"] = prefix.Length * 10 + 1, ["a2"] = prefix.Length * 10 + 2 });

    private static Blueprint MakeBlueprint() => new()
    {
        Name = "plan",
        First = new Step { Id = "s1" },
        Steps = [new Step { Id = "s1" }, new Step { Id = "s2" }],
        ByKey = new Dictionary<string, Step> { ["x"] = new Step { Id = "s2" } },
        Lead = new Activity { Id = "a1" },
        Activities = [new Activity { Id = "a1" }, new Activity { Id = "a2" }],
        ActivityByKey = new Dictionary<string, Activity> { ["y"] = new Activity { Id = "a2" } },
    };

    private static void AssertMapped(BlueprintModel model, string prefix)
    {
        Lookups lookups = MakeLookups(prefix);
        Assert.Equal(prefix + "one", model.First!.Title);
        Assert.Equal([prefix + "one", prefix + "two"], model.Steps.Select(step => step.Title));
        Assert.Equal(prefix + "two", model.ByKey["x"].Title);
        Assert.Equal(new ActivityModel("a1", lookups.Ranks["a1"]), model.Lead);
        Assert.Equal([lookups.Ranks["a1"], lookups.Ranks["a2"]], model.Activities.Select(activity => activity.Rank));
        Assert.Equal(lookups.Ranks["a2"], model.ActivityByKey["y"].Rank);
    }

    [Fact]
    public void ASetFunctionGetsTheValueOfTheCall()
    {
        StepModel model = Mapper<Step, StepModel>.With(MakeLookups("")).Map(new Step { Id = "s2" });

        Assert.Equal("s2", model.Id);
        Assert.Equal("two", model.Title);
    }

    [Fact]
    public void BothFunctionsAreReachedThroughMembersElementsAndDictionaries()
    {
        BlueprintModel model = Mapper<Blueprint, BlueprintModel>.With(MakeLookups("p-")).Map(MakeBlueprint());

        AssertMapped(model, "p-");
    }

    [Fact]
    public void TheValueIsInForceOnlyUntilTheCallReturns()
    {
        Mapper<Blueprint, BlueprintModel>.With(MakeLookups("p-")).Map(MakeBlueprint());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Step, StepModel>.Map(new Step { Id = "s1" }));
        Assert.Contains("this call has no value", error.Message);
    }

    [Fact]
    public void ASetFunctionWithoutAValueSaysWhichPairAndMember()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Step, StepModel>.Map(new Step { Id = "s1" }));

        Assert.Equal(
            "Mapper<Step, StepModel> sets StepModel.Title with a function that needs a Lookups, and this call has no value. Make the call with With(...).",
            error.Message);
    }

    [Fact]
    public void ASetFunctionReachedThroughANestedMemberWithoutAValueSaysTheSame()
    {
        Blueprint blueprint = new() { First = new Step { Id = "s1" } };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Blueprint, BlueprintModel>.Map(blueprint));

        Assert.Equal(
            "Mapper<Step, StepModel> sets StepModel.Title with a function that needs a Lookups, and this call has no value. Make the call with With(...).",
            error.Message);
    }

    [Fact]
    public void AConversionWithoutAValueSaysWhichConversion()
    {
        Blueprint blueprint = new() { Lead = new Activity { Id = "a1" } };

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Blueprint, BlueprintModel>.Map(blueprint));

        Assert.Equal(
            "The conversion from Activity to ActivityModel needs a Lookups, and this call has no value. Make the call with With(...).",
            error.Message);
    }

    [Fact]
    public void AValueOfTheWrongTypeSaysWhatItIs()
    {
        InvalidOperationException member = Assert.Throws<InvalidOperationException>(
            () => Mapper<Step, StepModel>.With("text").Map(new Step { Id = "s1" }));
        InvalidOperationException conversion = Assert.Throws<InvalidOperationException>(
            () => Mapper<Blueprint, BlueprintModel>.With(42).Map(new Blueprint { Lead = new Activity { Id = "a1" } }));

        Assert.Equal(
            "Mapper<Step, StepModel> sets StepModel.Title with a function that needs a Lookups, and the value of this call is a String. Make the call with With(...) and a Lookups.",
            member.Message);
        Assert.Equal(
            "The conversion from Activity to ActivityModel needs a Lookups, and the value of this call is a Int32. Make the call with With(...) and a Lookups.",
            conversion.Message);
    }

    [Fact]
    public void ANullValueIsNoValue()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Step, StepModel>.With<Lookups?>(null).Map(new Step { Id = "s1" }));

        Assert.Contains("this call has no value", error.Message);
    }

    [Fact]
    public void ANullValueReplacesTheOuterOneUntilTheInnerCallReturns()
    {
        Lookups outer = MakeLookups("o-");
        string? inner = null;
        InvalidOperationException? failure = null;

        Mapper<Gate, GateModel>.Configure(map => map.Set(model => model.Text, (Gate gate, Lookups lookups) =>
        {
            try
            {
                Mapper<Step, StepModel>.With<Lookups?>(null).Map(new Step { Id = "s1" });
            }
            catch (InvalidOperationException error)
            {
                failure = error;
            }

            inner = Mapper<Step, StepModel>.Map(new Step { Id = "s2" }).Title;
            return lookups.Titles["s1"];
        }));

        GateModel model = Mapper<Gate, GateModel>.With(outer).Map(new Gate());

        Assert.NotNull(failure);
        Assert.Equal("o-two", inner);
        Assert.Equal("o-one", model.Text);
    }

    public sealed class Gate;

    public sealed class GateModel
    {
        public string? Text { get; set; }
    }

    // A derived class and an interface as TContext.

    public interface IClock
    {
        int Hour { get; }
    }

    public class Clock : IClock
    {
        public int Hour { get; init; }
    }

    public sealed class FixedClock : Clock;

    public struct ClockValue : IClock
    {
        public int Hour { get; init; }
    }

    public sealed class Visit
    {
        public string Id { get; set; } = "";
    }

    public sealed class VisitModel
    {
        public string Id { get; set; } = "";

        public int ClassHour { get; set; }

        public int InterfaceHour { get; set; }
    }

    public sealed class Stamp
    {
        public string Id { get; set; } = "";
    }

    public sealed record StampModel(string Id, int Hour);

    private static void ConfigureVisit()
    {
        Mapper<Visit, VisitModel>.Configure(map => map
            .Set(model => model.ClassHour, (Visit _, Clock clock) => clock.Hour)
            .Set(model => model.InterfaceHour, (Visit _, IClock clock) => clock.Hour + 100));
    }

    [Fact]
    public void AClassItsDerivedClassesAndTheInterfacesItImplementsAreAllTContext()
    {
        ConfigureVisit();

        VisitModel fromDerived = Mapper<Visit, VisitModel>.With(new FixedClock { Hour = 7 }).Map(new Visit());
        VisitModel fromClass = Mapper<Visit, VisitModel>.With(new Clock { Hour = 8 }).Map(new Visit());

        Assert.Equal(7, fromDerived.ClassHour);
        Assert.Equal(107, fromDerived.InterfaceHour);
        Assert.Equal(8, fromClass.ClassHour);
        Assert.Equal(108, fromClass.InterfaceHour);
    }

    [Fact]
    public void AValueTypeValueIsBoxedOnceAndFoundThroughItsInterface()
    {
        Mapper<Stamp, StampModel>.Configure(map => map
            .Set(model => model.Hour, (Stamp _, IClock clock) => clock.Hour));

        StampModel model = Mapper<Stamp, StampModel>.With(new ClockValue { Hour = 9 }).Map(new Stamp { Id = "t" });

        Assert.Equal(9, model.Hour);
    }

    [Fact]
    public void AValueThatIsOnlyTheBaseClassIsNotADerivedContext()
    {
        Mapper<Visit, VisitModel2>.Configure(map => map
            .Set(model => model.Hour, (Visit _, FixedClock clock) => clock.Hour));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Visit, VisitModel2>.With(new Clock { Hour = 3 }).Map(new Visit()));

        Assert.Equal(
            "Mapper<Visit, VisitModel2> sets VisitModel2.Hour with a function that needs a FixedClock, and the value of this call is a Clock. Make the call with With(...) and a FixedClock.",
            error.Message);
    }

    public sealed class VisitModel2
    {
        public int Hour { get; set; }
    }

    // Nested calls.

    public sealed class Outer
    {
        public string Id { get; set; } = "";
    }

    public sealed class OuterModel
    {
        public string? Own { get; set; }

        public string? Plain { get; set; }

        public string? Inner { get; set; }

        public string? After { get; set; }
    }

    public sealed record Tenant(string Name);

    public sealed class Reading
    {
        public string Id { get; set; } = "";
    }

    public sealed class ReadingModel
    {
        public string? Tenant { get; set; }
    }

    [Fact]
    public void ACallWithoutAValueOfItsOwnKeepsTheOuterOneAndACallWithOneReplacesItUntilItReturns()
    {
        Mapper<Outer, OuterModel>.Configure(map => map
            .Set(model => model.Own, (Outer _, Tenant tenant) => tenant.Name)
            .Set(model => model.Plain, (Outer outer, Tenant _) => Mapper<Reading, ReadingModel>.Map(new Reading { Id = outer.Id }).Tenant)
            .Set(model => model.Inner, (Outer outer, Tenant _) => Mapper<Reading, ReadingModel>.With(new Tenant("inner")).Map(new Reading { Id = outer.Id }).Tenant)
            .Set(model => model.After, (Outer outer, Tenant _) => Mapper<Reading, ReadingModel>.Map(new Reading { Id = outer.Id }).Tenant));

        OuterModel model = Mapper<Outer, OuterModel>.With(new Tenant("outer")).Map(new Outer { Id = "o" });

        Assert.Equal("outer", model.Own);
        Assert.Equal("outer", model.Plain);
        Assert.Equal("inner", model.Inner);
        Assert.Equal("outer", model.After);
    }

    [Fact]
    public void TheOuterValueIsBackAfterAnInnerCallThatThrows()
    {
        string? afterwards = null;
        bool threw = false;

        Mapper<Gate2, Gate2Model>.Configure(map => map.Set(model => model.Text, (Gate2 _, Tenant outerTenant) =>
        {
            try
            {
                Mapper<Reading, ReadingModel>.With(new Tenant("inner")).Map(new Reading());
                Mapper<Step, StepModel>.With(new Tenant("wrong")).Map(new Step { Id = "s1" });
            }
            catch (InvalidOperationException)
            {
                threw = true;
            }

            afterwards = Mapper<Reading, ReadingModel>.Map(new Reading()).Tenant;
            return outerTenant.Name;
        }));

        Gate2Model model = Mapper<Gate2, Gate2Model>.With(new Tenant("outer")).Map(new Gate2());

        Assert.True(threw);
        Assert.Equal("outer", afterwards);
        Assert.Equal("outer", model.Text);
    }

    public sealed class Gate2;

    public sealed class Gate2Model
    {
        public string? Text { get; set; }
    }

    [Fact]
    public void AFailingCallLeavesNoValueBehindOnTheThread()
    {
        Assert.Throws<InvalidOperationException>(
            () => Mapper<Step, StepModel>.With("wrong").Map(new Step { Id = "s1" }));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Step, StepModel>.Map(new Step { Id = "s1" }));
        Assert.Contains("this call has no value", error.Message);
    }

    // Threads.

    [Fact]
    public async Task TwoThreadsWithDifferentValuesAtOnceEachSeeTheirOwn()
    {
        using ManualResetEventSlim start = new();
        using CountdownEvent ready = new(2);

        Task<BlueprintModel> Run(string prefix) => Task.Factory.StartNew(() =>
        {
            Lookups lookups = MakeLookups(prefix);
            ready.Signal();
            start.Wait();
            BlueprintModel last = null!;

            for (int i = 0; i < 200; i++)
            {
                last = Mapper<Blueprint, BlueprintModel>.With(lookups).Map(MakeBlueprint());
                AssertMapped(last, prefix);
            }

            return last;
        }, TaskCreationOptions.LongRunning);

        Task<BlueprintModel> first = Run("a-");
        Task<BlueprintModel> second = Run("bb-");
        ready.Wait();
        start.Set();

        AssertMapped(await first, "a-");
        AssertMapped(await second, "bb-");
    }

    // Other ways in.

    [Fact]
    public void MapIntoAnExistingTargetAndMapAllTakeTheValueToo()
    {
        Lookups lookups = MakeLookups("f-");
        StepModel target = new();

        Mapper<Step, StepModel>.With(lookups).Map(new Step { Id = "s2" }, target);
        List<StepModel> all = Mapper<Step, StepModel>.With(lookups).MapAll([new Step { Id = "s1" }, new Step { Id = "s2" }]);

        Assert.Equal("f-two", target.Title);
        Assert.Equal(["f-one", "f-two"], all.Select(model => model.Title));
    }

    [Fact]
    public void TheOneTypeFrontTakesTheValueForTheMethodsThatMapAtOnce()
    {
        Lookups lookups = MakeLookups("g-");
        StepModel target = new();
        MapperCall<StepModel> call = Mapper<StepModel>.With(lookups);

        Assert.Equal("g-one", call.Map(new Step { Id = "s1" }).Title);
        Assert.Equal("g-two", call.Map((object)new Step { Id = "s2" }).Title);
        Assert.Equal("g-one", call.Map(new Step { Id = "s1" }, target).Title);
        Assert.Equal("g-two", call.Map((object)new Step { Id = "s2" }, target).Title);
        Assert.Equal(["g-one", "g-two"], call.MapAll(new List<Step> { new() { Id = "s1" }, new() { Id = "s2" } }).Select(model => model.Title));
        Assert.Equal(["g-one"], call.MapAll((object)new List<Step> { new() { Id = "s1" } }).Select(model => model.Title));
    }

    [Fact]
    public void TheOneTypeFrontWithoutAValueIsTheSameError()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<StepModel>.Map(new Step { Id = "s1" }));

        Assert.Contains("this call has no value", error.Message);
    }

    // PreserveReferences with a value.

    public sealed class Node
    {
        public string Id { get; set; } = "";

        public Node? Next { get; set; }
    }

    public sealed class NodeModel
    {
        public string Id { get; set; } = "";

        public string? Title { get; set; }

        public NodeModel? Next { get; set; }
    }

    [Fact]
    public void APairThatPreservesReferencesAndNeedsAValueDoesBoth()
    {
        Mapper<Node, NodeModel>.Configure(map => map
            .PreserveReferences()
            .Set(model => model.Title, (Node node, Lookups lookups) => lookups.Titles[node.Id]));

        Node one = new() { Id = "s1" };
        Node two = new() { Id = "s2", Next = one };
        one.Next = two;

        NodeModel model = Mapper<Node, NodeModel>.With(MakeLookups("c-")).Map(one);

        Assert.Equal("c-one", model.Title);
        Assert.Equal("c-two", model.Next!.Title);
        Assert.Same(model, model.Next.Next);
    }

    // Configure twice.

    public sealed class Twice
    {
        public string Id { get; set; } = "";
    }

    public sealed class TwiceModel
    {
        public string Id { get; set; } = "";

        public string? Title { get; set; }
    }

    [Fact]
    public void ConfigureReplacesTheFunctionsOfAValueToo()
    {
        Mapper<Twice, TwiceModel>.Configure(map => map
            .Set(model => model.Title, (Twice twice, Lookups lookups) => lookups.Titles[twice.Id]));
        Assert.Equal("t-one", Mapper<Twice, TwiceModel>.With(MakeLookups("t-")).Map(new Twice { Id = "s1" }).Title);

        Mapper<Twice, TwiceModel>.Configure(map => map
            .Set(model => model.Title, twice => "plain " + twice.Id));

        Assert.Equal("plain s1", Mapper<Twice, TwiceModel>.Map(new Twice { Id = "s1" }).Title);
        Assert.Equal("plain s1", Mapper<Twice, TwiceModel>.With(MakeLookups("t-")).Map(new Twice { Id = "s1" }).Title);

        Mapper<Twice, TwiceModel>.Configure(map => map
            .Set(model => model.Title, (Twice twice, Lookups lookups) => lookups.Titles[twice.Id] + "!"));
        Assert.Equal("t-two!", Mapper<Twice, TwiceModel>.With(MakeLookups("t-")).Map(new Twice { Id = "s2" }).Title);
    }

    [Fact]
    public void ASetOnTheSameMemberAfterAValueFunctionNeedsNoValue()
    {
        Mapper<Twice, TwiceModel2>.Configure(map => map
            .Set(model => model.Title, (Twice twice, Lookups lookups) => lookups.Titles[twice.Id])
            .Set(model => model.Title, twice => "later " + twice.Id));

        Assert.Equal("later s1", Mapper<Twice, TwiceModel2>.Map(new Twice { Id = "s1" }).Title);
    }

    public sealed class TwiceModel2
    {
        public string? Title { get; set; }
    }

    // A conversion that is also used for the columns of a row and for a collection of values.

    public sealed class Money(decimal amount)
    {
        public decimal Amount { get; } = amount;
    }

    public sealed record Currency(string Code, decimal Rate);

    public sealed class Line
    {
        public decimal Price { get; set; }
    }

    public sealed class LineModel
    {
        public Money? Price { get; set; }
    }

    [Fact]
    public void AConversionWithAValueIsUsedForAnyMemberOfItsTypes()
    {
        MapperConversions.Add<decimal, Currency, Money>((amount, currency) => new Money(amount * currency.Rate));

        LineModel model = Mapper<Line, LineModel>.With(new Currency("EUR", 2m)).Map(new Line { Price = 5m });

        Assert.Equal(10m, model.Price!.Amount);
        Assert.Throws<InvalidOperationException>(() => Mapper<Line, LineModel>.Map(new Line { Price = 5m }));
    }

    // Projection.

    public sealed class Row
    {
        public string Id { get; set; } = "";
    }

    public sealed class RowModel
    {
        public string Id { get; set; } = "";

        public string? Title { get; set; }
    }

    [Fact]
    public void AProjectionRefusesAMemberSetWithAValue()
    {
        Mapper<Row, RowModel>.Configure(map => map
            .Set(model => model.Title, (Row row, Lookups lookups) => lookups.Titles[row.Id]));

        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Mapper<Row, RowModel>.Projection);

        Assert.Equal(
            "RowModel.Title is set by a function that takes a value for the call (Lookups), which a query cannot run. Configure it with SetExpression to use it in queries.",
            error.Message);
    }

    [Fact]
    public void AProjectionOfAPairThatDoesNotUseAValueIsAsBefore()
    {
        Mapper<Row, RowModel>.Configure(map => map
            .Set(model => model.Title, (Row row, Lookups lookups) => lookups.Titles[row.Id])
            .SetExpression(model => model.Title, row => row.Id + "!"));

        Assert.Equal("a!", Mapper<Row, RowModel>.Projection.Compile()(new Row { Id = "a" }).Title);
        Assert.Equal("a!", Mapper<Row, RowModel>.Map(new Row { Id = "a" }).Title);
    }

    // What the pairs that ask for nothing do.

    [Fact]
    public void APairThatAsksForNoValueIsMappedAsBeforeWhateverTheCallHolds()
    {
        Mapper<Row, RowModel3>.Configure(map => map.Set(model => model.Title, row => "x" + row.Id));

        Assert.Equal("xa", Mapper<Row, RowModel3>.Map(new Row { Id = "a" }).Title);
        Assert.Equal("xa", Mapper<Row, RowModel3>.With(123).Map(new Row { Id = "a" }).Title);
        Assert.Equal("xa", Mapper<RowModel3>.With("anything").Map(new Row { Id = "a" }).Title);
    }

    public sealed class RowModel3
    {
        public string? Title { get; set; }
    }

    // Writing has no call to make With on.

    public sealed class Weight(decimal grams)
    {
        public decimal Grams { get; } = grams;
    }

    public sealed class Parcel
    {
        public Weight? Content { get; set; }
    }

    [Fact]
    public void AConversionWithAValueGetsNoValueWhenWritingThroughATarget()
    {
        MapperConversions.Add<Weight, Currency, string>((weight, currency) => weight.Grams * currency.Rate + currency.Code);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => IsomerAce.Json.Json.Text(new Parcel { Content = new Weight(3m) }));

        Assert.Equal(
            "The conversion from Weight to String needs a Currency, and this call has no value. Make the call with With(...).",
            error.Message);
    }
}
