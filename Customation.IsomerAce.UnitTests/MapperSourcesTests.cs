namespace Customation.IsomerAce.UnitTests;

/// <summary>What registering a source accepts, and which registration a method is made with.</summary>
public sealed class MapperSourcesTests
{
    /// <summary>An item of this class's own, since the registry holds for the whole process.</summary>
    public sealed class Token(string text)
    {
        public string Text => text;
    }

    private sealed class First
    {
        public string? Label { get; set; }
    }

    private sealed class Second
    {
        public string? Label { get; set; }
    }

    private sealed class Third
    {
        public string? Label { get; set; }
    }

    private sealed class LabelSource(string label) : Source<Token>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<Token>? Find(IReadOnlyList<string> names)
            => Of<string, string>(static (token, text) => text + token.Text, label, "The label");
    }

    [Fact]
    public void ASourceIsNeeded()
    {
        Assert.Throws<ArgumentNullException>(() => MapperSources.Add<Token>(null!));
    }

    [Fact]
    public void NoSourceCanBeRegisteredForObject()
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => MapperSources.Add(new ObjectSourceStub()));

        Assert.StartsWith("An object is mapped as the class it is, so no source can be registered for object.", error.Message, StringComparison.Ordinal);
    }

    private sealed class ObjectSourceStub : Source<object>
    {
        protected override SourceValue<object>? Find(IReadOnlyList<string> names) => null;
    }

    [Fact]
    public void TheLastRegistrationWinsForMethodsMadeAfterItAndEarlierOnesKeepTheirs()
    {
        MapperSources.Add(new LabelSource("old:"));
        Assert.Equal("old:a", Mapper<First>.Map(new Token("a")).Label);

        MapperSources.Add(new LabelSource("new:"));

        // A pair compiled already keeps the source it was made with; a pair compiled later takes the new one.
        Assert.Equal("old:a", Mapper<First>.Map(new Token("a")).Label);
        Assert.Equal("new:a", Mapper<Second>.Map(new Token("a")).Label);
        Assert.Equal("new:b", Mapper<Third>.Map(new Token("b")).Label);
    }
}
