using System.Collections.Immutable;
using System.Linq.Expressions;

namespace IsomerAce.UnitTests;

/// <summary>
/// A copy with collections of its own: <c>CopyCollections</c> and
/// <c>EmptyCollectionsForNull</c> on a pair. Every scenario has its own types,
/// because the configuration of a pair is static.
/// </summary>
public sealed class CollectionCopiesTests
{
    // One marker type per scenario: Doc<Both> and Doc<Plain> are different pairs.
    public sealed class Plain;

    public sealed class Copying;

    public sealed class Emptying;

    public sealed class Both;

    public sealed class Filling;

    public sealed class Queried;

    public sealed class Replaced;

    public sealed class Given;

    public sealed class Step
    {
        public string Id { get; set; } = "";
    }

    public sealed class StepModel
    {
        public string Id { get; set; } = "";
    }

    /// <summary>A class that is mapped to itself: a member of each kind the engine builds.</summary>
    public sealed class Doc<TScenario>
    {
        public string? Title { get; set; }

        public byte[]? Blob { get; set; }

        public Step? Main { get; set; }

        public List<Step>? Steps { get; set; }

        public Step[]? Items { get; set; }

        public HashSet<string>? Tags { get; set; }

        public Dictionary<string, Step>? ByKey { get; set; }

        public List<List<Step>>? Rows { get; set; }
    }

    /// <summary>Members typed as the interfaces the engine builds.</summary>
    public sealed class View<TScenario>
    {
        public IReadOnlyList<Step>? ReadOnlyList { get; set; }

        public IList<Step>? List { get; set; }

        public ICollection<Step>? Collection { get; set; }

        public IEnumerable<Step>? Sequence { get; set; }

        public IReadOnlyCollection<Step>? ReadOnlyCollection { get; set; }

        public ISet<string>? Set { get; set; }

        public IDictionary<string, Step>? Dictionary { get; set; }

        public IReadOnlyDictionary<string, Step>? ReadOnlyDictionary { get; set; }
    }

    /// <summary>Collections that only a constructor sets.</summary>
    public sealed record Frozen<TScenario>(List<Step>? Steps, Step[]? Items, HashSet<string>? Tags, Dictionary<string, Step>? ByKey);

    private static Doc<TScenario> FullDoc<TScenario>() => new()
    {
        Title = "title",
        Blob = [1, 2, 3],
        Main = new Step { Id = "main" },
        Steps = [new Step { Id = "a" }, new Step { Id = "b" }],
        Items = [new Step { Id = "c" }],
        Tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Red", "Green" },
        ByKey = new Dictionary<string, Step>(StringComparer.OrdinalIgnoreCase) { ["One"] = new Step { Id = "1" } },
        Rows = [[new Step { Id = "r" }]],
    };

    private static void SameElements<T>(IEnumerable<T> expected, IEnumerable<T> actual)
        where T : class
    {
        T[] first = [.. expected];
        T[] second = [.. actual];

        Assert.Equal(first.Length, second.Length);

        for (int i = 0; i < first.Length; i++)
        {
            Assert.Same(first[i], second[i]);
        }
    }

    [Fact]
    public void WithoutTheSwitchesEveryCollectionIsShared()
    {
        Doc<Plain> doc = FullDoc<Plain>();
        Doc<Plain> copy = Mapper<Doc<Plain>, Doc<Plain>>.Map(doc);

        Assert.NotSame(doc, copy);
        Assert.Same(doc.Steps, copy.Steps);
        Assert.Same(doc.Items, copy.Items);
        Assert.Same(doc.Tags, copy.Tags);
        Assert.Same(doc.ByKey, copy.ByKey);
        Assert.Same(doc.Rows, copy.Rows);
    }

    [Fact]
    public void WithoutTheSwitchesANullStaysNull()
    {
        Doc<Plain> copy = Mapper<Doc<Plain>, Doc<Plain>>.Map(new Doc<Plain>());

        Assert.Null(copy.Steps);
        Assert.Null(copy.Items);
        Assert.Null(copy.Tags);
        Assert.Null(copy.ByKey);
    }

    [Fact]
    public void CopyCollectionsGivesEachKindACollectionOfItsOwn()
    {
        Mapper<Doc<Copying>, Doc<Copying>>.Configure(map => map.CopyCollections());
        Doc<Copying> doc = FullDoc<Copying>();

        Doc<Copying> copy = Mapper<Doc<Copying>, Doc<Copying>>.Map(doc);

        Assert.NotSame(doc.Steps, copy.Steps);
        Assert.IsType<List<Step>>(copy.Steps);
        SameElements(doc.Steps!, copy.Steps!);

        Assert.NotSame(doc.Items, copy.Items);
        Assert.IsType<Step[]>(copy.Items);
        SameElements(doc.Items!, copy.Items!);

        Assert.NotSame(doc.Tags, copy.Tags);
        Assert.Equal(doc.Tags, copy.Tags);

        Assert.NotSame(doc.ByKey, copy.ByKey);
        Assert.Same(doc.ByKey!["One"], copy.ByKey!["One"]);

        // Changing the copy leaves the original alone.
        copy.Steps!.Add(new Step());
        copy.Tags!.Add("Blue");
        copy.ByKey["Two"] = new Step();
        Assert.Equal(2, doc.Steps!.Count);
        Assert.Equal(2, doc.Tags!.Count);
        Assert.Single(doc.ByKey);
    }

    [Fact]
    public void CopyCollectionsKeepsTheComparerOfASetAndADictionary()
    {
        Mapper<Doc<Copying>, Doc<Copying>>.Configure(map => map.CopyCollections());
        Doc<Copying> copy = Mapper<Doc<Copying>, Doc<Copying>>.Map(FullDoc<Copying>());

        Assert.Same(StringComparer.OrdinalIgnoreCase, copy.Tags!.Comparer);
        Assert.Contains("RED", copy.Tags);
        Assert.Same(StringComparer.OrdinalIgnoreCase, copy.ByKey!.Comparer);
        Assert.True(copy.ByKey.ContainsKey("ONE"));
    }

    [Fact]
    public void CopyCollectionsPassesTheElementsOnAndDoesNotCopyElementCollections()
    {
        Mapper<Doc<Copying>, Doc<Copying>>.Configure(map => map.CopyCollections());
        Doc<Copying> doc = FullDoc<Copying>();
        Doc<Copying> copy = Mapper<Doc<Copying>, Doc<Copying>>.Map(doc);

        Assert.NotSame(doc.Rows, copy.Rows);
        Assert.Same(doc.Rows![0], copy.Rows![0]);
        Assert.Same(doc.Main, copy.Main);
    }

    [Fact]
    public void AStringAndAByteArrayAreSingleValues()
    {
        Mapper<Doc<Copying>, Doc<Copying>>.Configure(map => map.CopyCollections());
        Doc<Copying> doc = FullDoc<Copying>();
        Doc<Copying> copy = Mapper<Doc<Copying>, Doc<Copying>>.Map(doc);

        Assert.Same(doc.Title, copy.Title);
        Assert.Same(doc.Blob, copy.Blob);
    }

    [Fact]
    public void CopyCollectionsLeavesANullAlone()
    {
        Mapper<Doc<Copying>, Doc<Copying>>.Configure(map => map.CopyCollections());
        Doc<Copying> copy = Mapper<Doc<Copying>, Doc<Copying>>.Map(new Doc<Copying>());

        Assert.Null(copy.Steps);
        Assert.Null(copy.Items);
        Assert.Null(copy.Tags);
        Assert.Null(copy.ByKey);
    }

    [Fact]
    public void EmptyCollectionsForNullAloneMakesEmptyOnesAndSharesTheOthers()
    {
        Mapper<Doc<Emptying>, Doc<Emptying>>.Configure(map => map.EmptyCollectionsForNull());

        Doc<Emptying> empty = Mapper<Doc<Emptying>, Doc<Emptying>>.Map(new Doc<Emptying>());

        Assert.NotNull(empty.Steps);
        Assert.Empty(empty.Steps);
        Assert.IsType<List<Step>>(empty.Steps);
        Assert.NotNull(empty.Items);
        Assert.Empty(empty.Items);
        Assert.NotNull(empty.Tags);
        Assert.Empty(empty.Tags);
        Assert.NotNull(empty.ByKey);
        Assert.Empty(empty.ByKey);
        Assert.NotNull(empty.Rows);
        Assert.Null(empty.Title);
        Assert.Null(empty.Blob);

        Doc<Emptying> doc = FullDoc<Emptying>();
        Doc<Emptying> shared = Mapper<Doc<Emptying>, Doc<Emptying>>.Map(doc);

        Assert.Same(doc.Steps, shared.Steps);
        Assert.Same(doc.Tags, shared.Tags);
        Assert.Same(doc.ByKey, shared.ByKey);
    }

    [Fact]
    public void TheEmptyCollectionsAreNotShared()
    {
        Mapper<Doc<Emptying>, Doc<Emptying>>.Configure(map => map.EmptyCollectionsForNull());

        Doc<Emptying> first = Mapper<Doc<Emptying>, Doc<Emptying>>.Map(new Doc<Emptying>());
        Doc<Emptying> second = Mapper<Doc<Emptying>, Doc<Emptying>>.Map(new Doc<Emptying>());

        Assert.NotSame(first.Steps, second.Steps);
        first.Steps!.Add(new Step());
        Assert.Empty(second.Steps!);
    }

    [Fact]
    public void BothTogetherCopyWhatIsThereAndMakeEmptyWhatIsNull()
    {
        Mapper<Doc<Both>, Doc<Both>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());

        Doc<Both> doc = FullDoc<Both>();
        doc.Steps = null;
        doc.Tags = null;
        Doc<Both> copy = Mapper<Doc<Both>, Doc<Both>>.Map(doc);

        Assert.NotNull(copy.Steps);
        Assert.Empty(copy.Steps);
        Assert.NotNull(copy.Tags);
        Assert.Empty(copy.Tags);
        Assert.NotSame(doc.Items, copy.Items);
        SameElements(doc.Items!, copy.Items!);
        Assert.NotSame(doc.ByKey, copy.ByKey);
        Assert.Same(StringComparer.OrdinalIgnoreCase, copy.ByKey!.Comparer);
    }

    [Fact]
    public void TheOneTypeFrontMapsThroughThePairAndItsSwitches()
    {
        Mapper<Doc<Both>, Doc<Both>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        Doc<Both> doc = FullDoc<Both>();

        Doc<Both> copy = Mapper<Doc<Both>>.Map(doc);

        Assert.NotSame(doc.Steps, copy.Steps);
        Assert.Empty(Mapper<Doc<Both>>.Map(new Doc<Both>()).Tags!);
    }

    [Fact]
    public void MapAllGivesEveryElementCollectionsOfItsOwn()
    {
        Mapper<Doc<Both>, Doc<Both>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        List<Doc<Both>> docs = [FullDoc<Both>(), new Doc<Both>()];

        List<Doc<Both>> copies = Mapper<Doc<Both>, Doc<Both>>.MapAll(docs);

        Assert.NotSame(docs[0].Steps, copies[0].Steps);
        Assert.Empty(copies[1].Steps!);
    }

    [Fact]
    public void AMemberTypedAsAnInterfaceGetsTheCollectionTheEngineBuildsForIt()
    {
        Mapper<View<Both>, View<Both>>.Configure(map => map.CopyCollections());
        Step[] steps = [new Step { Id = "a" }, new Step { Id = "b" }];
        View<Both> view = new()
        {
            ReadOnlyList = steps,
            List = steps,
            Collection = new List<Step>(steps),
            Sequence = steps,
            ReadOnlyCollection = new List<Step>(steps),
            Set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "x" },
            Dictionary = new Dictionary<string, Step>(StringComparer.OrdinalIgnoreCase) { ["k"] = steps[0] },
            ReadOnlyDictionary = new Dictionary<string, Step> { ["k"] = steps[1] },
        };

        View<Both> copy = Mapper<View<Both>, View<Both>>.Map(view);

        Assert.IsType<List<Step>>(copy.ReadOnlyList);
        Assert.IsType<List<Step>>(copy.List);
        Assert.IsType<List<Step>>(copy.Collection);
        Assert.IsType<List<Step>>(copy.Sequence);
        Assert.IsType<List<Step>>(copy.ReadOnlyCollection);
        Assert.NotSame(view.Collection, copy.Collection);
        Assert.NotSame(view.ReadOnlyCollection, copy.ReadOnlyCollection);
        SameElements(steps, copy.ReadOnlyList!);
        SameElements(steps, copy.List!);
        SameElements(steps, copy.Sequence!);

        HashSet<string> set = Assert.IsType<HashSet<string>>(copy.Set);
        Assert.NotSame(view.Set, copy.Set);
        Assert.Same(StringComparer.OrdinalIgnoreCase, set.Comparer);

        Dictionary<string, Step> dictionary = Assert.IsType<Dictionary<string, Step>>(copy.Dictionary);
        Assert.Same(StringComparer.OrdinalIgnoreCase, dictionary.Comparer);
        Assert.Same(steps[0], dictionary["K"]);

        Dictionary<string, Step> readOnly = Assert.IsType<Dictionary<string, Step>>(copy.ReadOnlyDictionary);
        Assert.NotSame(view.ReadOnlyDictionary, copy.ReadOnlyDictionary);
        Assert.Same(steps[1], readOnly["k"]);
    }

    [Fact]
    public void ANullInterfaceTypedMemberBecomesAnEmptyCollectionOfItsKind()
    {
        Mapper<View<Emptying>, View<Emptying>>.Configure(map => map.EmptyCollectionsForNull());

        View<Emptying> copy = Mapper<View<Emptying>, View<Emptying>>.Map(new View<Emptying>());

        Assert.IsType<List<Step>>(copy.ReadOnlyList);
        Assert.IsType<List<Step>>(copy.List);
        Assert.IsType<List<Step>>(copy.Collection);
        Assert.IsType<List<Step>>(copy.Sequence);
        Assert.IsType<List<Step>>(copy.ReadOnlyCollection);
        Assert.IsType<HashSet<string>>(copy.Set);
        Assert.IsType<Dictionary<string, Step>>(copy.Dictionary);
        Assert.IsType<Dictionary<string, Step>>(copy.ReadOnlyDictionary);
        Assert.Empty(copy.ReadOnlyList!);
        Assert.Empty(copy.Dictionary!);
    }

#if NET8_0_OR_GREATER
    public sealed class SetView<TScenario>
    {
        public IReadOnlySet<string>? ReadOnlySet { get; set; }
    }

    [Fact]
    public void ASetTypedAsItsReadOnlyInterfaceIsCopiedAndMadeEmpty()
    {
        Mapper<SetView<Both>, SetView<Both>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        HashSet<string> original = new(StringComparer.OrdinalIgnoreCase) { "x" };

        SetView<Both> copy = Mapper<SetView<Both>, SetView<Both>>.Map(new SetView<Both> { ReadOnlySet = original });
        SetView<Both> empty = Mapper<SetView<Both>, SetView<Both>>.Map(new SetView<Both>());

        HashSet<string> set = Assert.IsType<HashSet<string>>(copy.ReadOnlySet);
        Assert.NotSame(original, set);
        Assert.Same(StringComparer.OrdinalIgnoreCase, set.Comparer);
        Assert.IsType<HashSet<string>>(empty.ReadOnlySet);
        Assert.Empty(empty.ReadOnlySet!);
    }
#endif

    [Fact]
    public void ConstructorParametersThatAreCollectionsAreCopiedAndMadeEmpty()
    {
        Mapper<Frozen<Both>, Frozen<Both>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        Frozen<Both> frozen = new(
            [new Step { Id = "a" }],
            [new Step { Id = "b" }],
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "x" },
            new Dictionary<string, Step>(StringComparer.OrdinalIgnoreCase) { ["k"] = new Step() });

        Frozen<Both> copy = Mapper<Frozen<Both>, Frozen<Both>>.Map(frozen);

        Assert.NotSame(frozen.Steps, copy.Steps);
        SameElements(frozen.Steps!, copy.Steps!);
        Assert.NotSame(frozen.Items, copy.Items);
        SameElements(frozen.Items!, copy.Items!);
        Assert.NotSame(frozen.Tags, copy.Tags);
        Assert.Same(StringComparer.OrdinalIgnoreCase, copy.Tags!.Comparer);
        Assert.NotSame(frozen.ByKey, copy.ByKey);
        Assert.Same(StringComparer.OrdinalIgnoreCase, copy.ByKey!.Comparer);

        Frozen<Both> empty = Mapper<Frozen<Both>, Frozen<Both>>.Map(new Frozen<Both>(null, null, null, null));

        Assert.Empty(empty.Steps!);
        Assert.Empty(empty.Items!);
        Assert.Empty(empty.Tags!);
        Assert.Empty(empty.ByKey!);
    }

    [Fact]
    public void WithoutTheSwitchesConstructorParametersAreShared()
    {
        Frozen<Plain> frozen = new([new Step()], [new Step()], [], []);

        Frozen<Plain> copy = Mapper<Frozen<Plain>, Frozen<Plain>>.Map(frozen);

        Assert.Same(frozen.Steps, copy.Steps);
        Assert.Same(frozen.Items, copy.Items);
    }

    [Fact]
    public void ACopyOntoAnExistingTargetGetsCollectionsOfItsOwn()
    {
        Mapper<Doc<Filling>, Doc<Filling>>.Configure(map => map.CopyCollections());
        Doc<Filling> doc = FullDoc<Filling>();
        Doc<Filling> target = new() { Steps = [new Step { Id = "old" }] };

        Doc<Filling> result = Mapper<Doc<Filling>, Doc<Filling>>.Map(doc, target);

        Assert.Same(target, result);
        Assert.NotSame(doc.Steps, target.Steps);
        SameElements(doc.Steps!, target.Steps!);
        Assert.Same(StringComparer.OrdinalIgnoreCase, target.Tags!.Comparer);
    }

    [Fact]
    public void ANullOntoAnExistingTargetReplacesWhatItHeldWithAnEmptyCollection()
    {
        Mapper<Doc<Filling>, Doc<Filling>>.Configure(map => map.EmptyCollectionsForNull());
        Doc<Filling> held = new() { Steps = [new Step { Id = "old" }], Tags = ["old"] };

        Mapper<Doc<Filling>, Doc<Filling>>.Map(new Doc<Filling>(), held);

        Assert.NotNull(held.Steps);
        Assert.Empty(held.Steps);
        Assert.NotNull(held.Tags);
        Assert.Empty(held.Tags);
        Assert.NotNull(held.Items);
        Assert.Empty(held.Items);
    }

    [Fact]
    public void ANullOntoAnExistingTargetWithoutTheSwitchPassesTheNullOn()
    {
        Doc<Plain> held = new() { Steps = [new Step { Id = "old" }] };

        Mapper<Doc<Plain>, Doc<Plain>>.Map(new Doc<Plain>(), held);

        Assert.Null(held.Steps);
    }

    public sealed class Source
    {
        public List<Step>? Steps { get; set; }

        public Step[]? Items { get; set; }

        public Dictionary<string, Step>? ByKey { get; set; }

        public List<string>? Tags { get; set; }

        public ImmutableArray<Step> Frozen { get; set; }
    }

    public sealed class Model
    {
        public List<StepModel>? Steps { get; set; }

        public HashSet<StepModel>? Items { get; set; }

        public Dictionary<string, StepModel>? ByKey { get; set; }

        public string[]? Tags { get; set; }

        public IReadOnlyList<Step>? Frozen { get; set; }
    }

    public sealed class Source2
    {
        public List<Step>? Steps { get; set; }

        public Step[]? Items { get; set; }

        public Dictionary<string, Step>? ByKey { get; set; }

        public List<string>? Tags { get; set; }
    }

    public sealed class Model2
    {
        public List<StepModel>? Steps { get; set; }

        public HashSet<StepModel>? Items { get; set; }

        public Dictionary<string, StepModel>? ByKey { get; set; }

        public string[]? Tags { get; set; }
    }

    [Fact]
    public void ANullBecomesEmptyAlsoWhereTheMemberAndTheSourceDifferInType()
    {
        Mapper<Source, Model>.Configure(map => map.EmptyCollectionsForNull());

        Model model = Mapper<Source, Model>.Map(new Source());

        Assert.NotNull(model.Steps);
        Assert.Empty(model.Steps);
        Assert.NotNull(model.Items);
        Assert.Empty(model.Items);
        Assert.NotNull(model.ByKey);
        Assert.Empty(model.ByKey);
        Assert.NotNull(model.Tags);
        Assert.Empty(model.Tags);
    }

    [Fact]
    public void ACollectionThatIsThereIsMappedAsBeforeWhereTheTypesDiffer()
    {
        Mapper<Source, Model>.Configure(map => map.EmptyCollectionsForNull());

        Model model = Mapper<Source, Model>.Map(new Source
        {
            Steps = [new Step { Id = "a" }],
            Items = [new Step { Id = "b" }],
            ByKey = new Dictionary<string, Step> { ["k"] = new Step { Id = "c" } },
            Tags = ["x"],
        });

        Assert.Equal("a", model.Steps![0].Id);
        Assert.Equal("b", Assert.Single(model.Items!).Id);
        Assert.Equal("c", model.ByKey!["k"].Id);
    }

    [Fact]
    public void WithoutTheSwitchANullPassesOnAsNullWhereTheTypesDiffer()
    {
        Model2 model = Mapper<Source2, Model2>.Map(new Source2());

        Assert.Null(model.Steps);
        Assert.Null(model.Items);
        Assert.Null(model.ByKey);
        Assert.Null(model.Tags);
    }

    [Fact]
    public void ANullOntoAnExistingTargetBecomesEmptyWhereTheTypesDiffer()
    {
        Mapper<Source, Model>.Configure(map => map.EmptyCollectionsForNull());
        Model held = new() { Steps = [new StepModel { Id = "old" }] };

        Mapper<Source, Model>.Map(new Source(), held);

        Assert.Empty(held.Steps!);
    }

    public sealed class Holder
    {
        public Doc<Given>? Inner { get; set; }
    }

    public sealed class Flat
    {
        public List<Step>? InnerSteps { get; set; }
    }

    [Fact]
    public void AValueThatIsMissingBecauseAnObjectOnTheWayIsNullIsNotMadeEmpty()
    {
        Mapper<Holder, Flat>.Configure(map => map.EmptyCollectionsForNull());

        Flat none = Mapper<Holder, Flat>.Map(new Holder());
        Flat nothing = Mapper<Holder, Flat>.Map(new Holder { Inner = new Doc<Given>() });

        Assert.Null(none.InnerSteps);
        Assert.NotNull(nothing.InnerSteps);
        Assert.Empty(nothing.InnerSteps);
    }

    [Fact]
    public void AStructCollectionAssignedToAnInterfaceIsCopied()
    {
        Mapper<Source, Model>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        Step[] steps = [new Step { Id = "a" }];

        Model model = Mapper<Source, Model>.Map(new Source { Frozen = ImmutableArray.Create(steps) });

        List<Step> list = Assert.IsType<List<Step>>(model.Frozen);
        SameElements(steps, list);
    }

    public class Animal
    {
        public string Name { get; set; } = "";
    }

    public sealed class Dog : Animal;

    public sealed class Kennel
    {
        public List<Dog>? Dogs { get; set; }

        public Dog[]? Pack { get; set; }

    }

    public sealed class Shelter
    {
        public IEnumerable<Animal>? Dogs { get; set; }

        public Animal[]? Pack { get; set; }

    }

    [Fact]
    public void ACollectionOfDerivedElementsAssignedToABaseTypedMemberIsCopiedWithTheSameElements()
    {
        Mapper<Kennel, Shelter>.Configure(map => map.CopyCollections());
        Dog rex = new() { Name = "Rex" };
        Kennel kennel = new()
        {
            Dogs = [rex],
            Pack = [rex],
        };

        Shelter shelter = Mapper<Kennel, Shelter>.Map(kennel);

        Assert.IsType<List<Animal>>(shelter.Dogs);
        Assert.Same(rex, Assert.Single(shelter.Dogs!));
        Assert.IsType<Animal[]>(shelter.Pack);
        Assert.Same(rex, Assert.Single(shelter.Pack!));
    }

    public sealed class Outer<TScenario>
    {
        public Doc<TScenario>? Inner { get; set; }

        public List<Step>? Steps { get; set; }
    }

    [Fact]
    public void ANestedObjectOfTheSameClassIsPassedOnWithItsCollections()
    {
        Mapper<Outer<Both>, Outer<Both>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        Outer<Both> outer = new() { Inner = FullDoc<Both>(), Steps = [new Step()] };

        Outer<Both> copy = Mapper<Outer<Both>, Outer<Both>>.Map(outer);

        Assert.Same(outer.Inner, copy.Inner);
        Assert.Same(outer.Inner!.Steps, copy.Inner!.Steps);
        Assert.NotSame(outer.Steps, copy.Steps);
    }

    public sealed class OuterModel<TScenario>
    {
        public InnerModel? Inner { get; set; }

        public List<Step>? Steps { get; set; }
    }

    public sealed class InnerModel
    {
        public List<Step>? Steps { get; set; }

        public HashSet<string>? Tags { get; set; }
    }

    [Fact]
    public void ANestedObjectMappedThroughItsOwnPairFollowsThatPair()
    {
        Mapper<Outer<Both>, OuterModel<Both>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        Outer<Both> outer = new() { Inner = new Doc<Both> { Steps = [new Step()] }, Steps = [new Step()] };

        OuterModel<Both> model = Mapper<Outer<Both>, OuterModel<Both>>.Map(outer);

        // The pair of the nested object sets neither switch: a list is passed on, a null stays null.
        Assert.Same(outer.Inner.Steps, model.Inner!.Steps);
        Assert.Null(model.Inner.Tags);
        Assert.NotSame(outer.Steps, model.Steps);
    }

    public sealed class Unbuildable
    {
        public ImmutableList<Step>? Steps { get; set; }
    }

    public sealed class Mine : List<Step>;

    public sealed class OwnKind
    {
        public Mine? Steps { get; set; }
    }

    public sealed class Needs
    {
        public ImmutableList<Step>? Steps { get; set; }
    }

    public sealed class NeedsToo
    {
        public ImmutableList<Step>? Steps { get; set; }
    }

    [Fact]
    public void ACollectionTypeTheEngineCannotBuildIsAnErrorWhenThePairIsCompiled()
    {
        Mapper<Unbuildable, Unbuildable>.Configure(map => map.CopyCollections());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Unbuildable, Unbuildable>.Map(new Unbuildable()));

        Assert.Equal(
            "Unbuildable.Steps (ImmutableList`1) cannot be copied by CopyCollections: the engine builds no collection of that type. "
            + "Give it a value with Set, or leave it alone with Ignore.",
            error.Message);
    }

    [Fact]
    public void AnEmptyCollectionOfATypeTheEngineCannotBuildIsAnErrorToo()
    {
        Mapper<Needs, Needs>.Configure(map => map.EmptyCollectionsForNull());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Needs, Needs>.Map(new Needs()));

        Assert.Equal(
            "Needs.Steps (ImmutableList`1) cannot be made empty for null by EmptyCollectionsForNull: the engine builds no collection of that type. "
            + "Give it a value with Set, or leave it alone with Ignore.",
            error.Message);
    }

    [Fact]
    public void AClassOfYourOwnThatIsACollectionIsAnErrorToo()
    {
        Mapper<OwnKind, OwnKind>.Configure(map => map.CopyCollections());

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<OwnKind, OwnKind>.Map(new OwnKind()));

        Assert.Equal(
            "OwnKind.Steps (Mine) cannot be copied by CopyCollections: the engine builds no collection of that type. "
            + "Give it a value with Set, or leave it alone with Ignore.",
            error.Message);
    }

    [Fact]
    public void SetAndIgnoreAreTheWayOutOfThatError()
    {
        Mapper<Unbuildable, Unbuildable>.Configure(map => map
            .CopyCollections()
            .EmptyCollectionsForNull()
            .Set(target => target.Steps, source => source.Steps));
        ImmutableList<Step> steps = ImmutableList.Create(new Step());

        Unbuildable set = Mapper<Unbuildable, Unbuildable>.Map(new Unbuildable { Steps = steps });

        Assert.Equal(steps, set.Steps);

        Mapper<Needs, NeedsToo>.Configure(map => map.CopyCollections().Ignore(target => target.Steps));

        Assert.Null(Mapper<Needs, NeedsToo>.Map(new Needs { Steps = steps }).Steps);
    }

    [Fact]
    public void AValueGivenWithSetIsTheCallersOwnAndIsLeftAsItIs()
    {
        Mapper<Doc<Given>, Doc<Given>>.Configure(map => map
            .CopyCollections()
            .EmptyCollectionsForNull()
            .Set(target => target.Steps, source => source.Steps));
        Doc<Given> doc = FullDoc<Given>();

        Doc<Given> copy = Mapper<Doc<Given>, Doc<Given>>.Map(doc);
        Doc<Given> empty = Mapper<Doc<Given>, Doc<Given>>.Map(new Doc<Given>());

        Assert.Same(doc.Steps, copy.Steps);
        Assert.NotSame(doc.Tags, copy.Tags);
        Assert.Null(empty.Steps);
        Assert.Empty(empty.Tags!);
    }

    [Fact]
    public void ConfigureReplacesTheSwitchesAsItReplacesTheRest()
    {
        Mapper<Doc<Replaced>, Doc<Replaced>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        Assert.NotNull(Mapper<Doc<Replaced>, Doc<Replaced>>.Map(new Doc<Replaced>()).Steps);

        Mapper<Doc<Replaced>, Doc<Replaced>>.Configure(map => map.Ignore(target => target.Title));
        Doc<Replaced> doc = FullDoc<Replaced>();

        Assert.Null(Mapper<Doc<Replaced>, Doc<Replaced>>.Map(new Doc<Replaced>()).Steps);
        Assert.Same(doc.Steps, Mapper<Doc<Replaced>, Doc<Replaced>>.Map(doc).Steps);
    }

    [Fact]
    public void AQueryIgnoresTheSwitches()
    {
        Mapper<Doc<Queried>, Doc<Queried>>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        Mapper<Unbuildable, Unbuildable>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        List<Doc<Queried>> docs = [FullDoc<Queried>(), new Doc<Queried>()];

        List<Doc<Queried>> projected = [.. docs.AsQueryable().Select(Mapper<Doc<Queried>, Doc<Queried>>.Projection)];

        Assert.Same(docs[0].Steps, projected[0].Steps);
        Assert.Null(projected[1].Steps);
        Assert.Null(projected[1].Tags);

        // A pair that cannot be copied is no error in a query: nothing is copied there.
        Expression<Func<Unbuildable, Unbuildable>> projection = Mapper<Unbuildable, Unbuildable>.Projection;
        Assert.NotNull(projection);
    }

    public sealed class ViewHolder
    {
        public Memory<int> View { get; set; }
    }

    [Fact]
    public void AMemoryIsAViewAndIsPassedOnNotCopied()
    {
        Mapper<ViewHolder, ViewHolder>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());
        int[] items = [1, 2];

        ViewHolder copy = Mapper<ViewHolder, ViewHolder>.Map(new ViewHolder { View = items });
        copy.View.Span[0] = 9;

        Assert.Equal(9, items[0]);
    }
}
