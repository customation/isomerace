namespace IsomerAce.UnitTests;

/// <summary>The example of docs/objects.md and docs/mapper.md for a copy with collections of its own, as it is written there.</summary>
public sealed class CollectionCopiesDocumentationTests
{
    public sealed class Step
    {
        public string Id { get; set; } = "";
    }

    public sealed class Draft
    {
        public List<Step>? Steps { get; set; }

        public List<string>? Tags { get; set; }
    }

    [Fact]
    public void TheExampleGivesTheCopyListsOfItsOwn()
    {
        Mapper<Draft, Draft>.Configure(map => map.CopyCollections().EmptyCollectionsForNull());

        Draft draft = new() { Steps = [new Step { Id = "a" }, new Step { Id = "b" }] };
        Draft copy = Mapper<Draft, Draft>.Map(draft);
        // copy.Steps is a new List<Step> with the same Step objects; copy.Tags, null on the original, is an empty list

        Assert.NotSame(draft.Steps, copy.Steps);
        Assert.Equal(2, copy.Steps!.Count);
        Assert.Same(draft.Steps![0], copy.Steps[0]);
        Assert.Null(draft.Tags);
        Assert.NotNull(copy.Tags);
        Assert.Empty(copy.Tags);

        copy.Steps.Add(new Step { Id = "c" });
        Assert.Equal(2, draft.Steps.Count);
    }
}
