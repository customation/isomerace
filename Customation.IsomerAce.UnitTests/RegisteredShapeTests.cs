namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A type with a source registered is one item, also when it would be read
/// another way without: a dictionary with string keys is read by its keys, a
/// list is its elements. Once registered, such a type is read through its source.
/// </summary>
public sealed class RegisteredShapeTests
{
    /// <summary>A dictionary of this class's own: its values are read by the source, not by key.</summary>
    public sealed class Bag : Dictionary<string, string>
    {
    }

    /// <summary>A list of this class's own: it is one item that has a count, not a list of items.</summary>
    public sealed class Words : List<string>
    {
    }

    private sealed class Summary
    {
        public int Count { get; set; }

        public string? First { get; set; }

        public string? Lead { get; set; }
    }

    private sealed class Holder
    {
        public Bag? Bag { get; set; }

        public Words? Words { get; set; }

        public List<Words> Many { get; set; } = [];
    }

    private sealed class HolderDto
    {
        public Summary? Bag { get; set; }

        public Summary? Words { get; set; }

        public List<Summary> Many { get; set; } = [];
    }

    private sealed class BagSource : Source<Bag>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<Bag>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Count" => Of(static bag => bag.Count, "The number of keys"),
            "First" => Of(static bag => bag.Keys.OrderBy(key => key, StringComparer.Ordinal).FirstOrDefault(), "The first key"),
            "Lead" => Of(static bag => "bag", "The kind"),
            _ => null,
        };
    }

    private sealed class WordsSource : Source<Words>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<Words>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Count" => Of(static words => words.Count, "The number of words"),
            "First" => Of(static words => words.FirstOrDefault(), "The first word"),
            "Lead" => Of(static words => "words", "The kind"),
            _ => null,
        };
    }

    static RegisteredShapeTests()
    {
        MapperSources.Add(new BagSource());
        MapperSources.Add(new WordsSource());
    }

    private static Bag MakeBag(params string[] keys)
    {
        Bag bag = [];
        foreach (string key in keys)
        {
            bag[key] = "value";
        }

        return bag;
    }

    [Fact]
    public void ADictionaryWithASourceIsReadThroughTheSourceAndNotByItsKeys()
    {
        // Without a source, Count would be the key "Count"; the keys here are not looked at at all.
        Summary summary = Mapper<Summary>.Map(MakeBag("Count", "zeta", "alpha"));

        Assert.Equal(3, summary.Count);
        Assert.Equal("Count", summary.First);
        Assert.Equal("bag", summary.Lead);
    }

    [Fact]
    public void ADictionaryWithoutASourceIsStillReadByItsKeys()
    {
        Dictionary<string, string> plain = new() { ["Count"] = "5", ["First"] = "x" };

        Summary summary = Mapper<Summary>.Map(plain);

        Assert.Equal(5, summary.Count);
        Assert.Equal("x", summary.First);
        Assert.Null(summary.Lead);
    }

    [Fact]
    public void AListWithASourceIsOneItemWhoseValuesTheSourceSays()
    {
        Words words = ["first", "second"];

        Summary summary = Mapper<Summary>.Map(words);

        Assert.Equal(2, summary.Count);
        Assert.Equal("first", summary.First);
        Assert.Equal("words", summary.Lead);
    }

    [Fact]
    public void AListWithASourceIsNotMappedElementByElement()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Summary>.MapAll(new Words { "a" }));

        Assert.Equal("Words is one item. Use Map.", error.Message);
    }

    [Fact]
    public void AListOfSuchItemsIsAListOfItems()
    {
        List<Words> lists = [["a", "b"], ["c"]];

        Assert.Equal([2, 1], Mapper<Summary>.MapAll(lists).Select(summary => summary.Count));
        Assert.Equal([2, 1], Mapper<Words, Summary>.MapAll(lists).Select(summary => summary.Count));
    }

    [Fact]
    public void AListWithASourceCanNotBeMappedOntoAnObjectsMembersOfItsOwnElements()
    {
        // The list is an item: filling an existing object reads its values, as mapping does.
        Summary existing = new() { Lead = "kept" };

        Mapper<Summary>.Map(new Words { "only" }, existing);

        Assert.Equal(1, existing.Count);
        Assert.Equal("words", existing.Lead);
    }

    [Fact]
    public void MembersOfSuchTypesBecomeObjectsThroughTheirSources()
    {
        Holder holder = new()
        {
            Bag = MakeBag("b", "a"),
            Words = ["x", "y", "z"],
            Many = [["p"], ["q", "r"]],
        };

        HolderDto dto = Mapper<Holder, HolderDto>.Map(holder);

        Assert.Equal(2, dto.Bag!.Count);
        Assert.Equal("a", dto.Bag.First);
        Assert.Equal(3, dto.Words!.Count);
        Assert.Equal("x", dto.Words.First);
        Assert.Equal([1, 2], dto.Many.Select(summary => summary.Count));
    }

    [Fact]
    public void AListOfSuchTypesIsNotAListOfTheirElements()
    {
        Holder holder = new() { Many = [["p", "q"]] };

        // List<Words> to List<Summary>: one summary per Words, not one per word.
        Assert.Single(Mapper<Holder, HolderDto>.Map(holder).Many);
    }
}
