namespace IsomerAce.UnitTests;

/// <summary>The interface example of docs/objects.md and docs/mapper.md, as it is written there.</summary>
public sealed class InterfaceSourceDocumentationTests
{
    public interface IEntity
    {
        string Id { get; }
    }

    public interface INamed : IEntity
    {
        string Name { get; }
    }

    public interface IBlueprint : INamed
    {
        int Version { get; }
    }

    public sealed class BlueprintModel
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public int Version { get; set; }
    }

    private sealed class Blueprint : IBlueprint
    {
        public string Id => "b1";

        public string Name => "first";

        public int Version => 2;
    }

    [Fact]
    public void TheInterfaceExampleMapsIdNameAndVersion()
    {
        IBlueprint blueprint = new Blueprint();

        BlueprintModel model = Mapper<IBlueprint, BlueprintModel>.Map(blueprint);   // Id, Name and Version

        Assert.Equal("b1", model.Id);
        Assert.Equal("first", model.Name);
        Assert.Equal(2, model.Version);
    }

    [Fact]
    public void TheOneTypeFrontMapsTheInheritedMembersToo()
    {
        IBlueprint blueprint = new Blueprint();

        BlueprintModel model = Mapper<BlueprintModel>.Map<IBlueprint>(blueprint);

        Assert.Equal("b1", model.Id);
        Assert.Equal("first", model.Name);
    }
}
