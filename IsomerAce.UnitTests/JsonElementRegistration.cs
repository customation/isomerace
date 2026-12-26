namespace IsomerAce.UnitTests;

/// <summary>
/// The tests that register a source for <see cref="System.Text.Json.JsonElement"/>, which holds for the whole process, and those that
/// share a class with one. They run while no test of another collection does: every class that reads JSON maps that type.
/// </summary>
[CollectionDefinition("JsonElementRegistration", DisableParallelization = true)]
public sealed class JsonElementRegistration
{
    [Fact]
    public void EveryClassThatRegistersForAJsonElementRunsAlone()
    {
        CollectionDefinitionAttribute definition = Assert.IsType<CollectionDefinitionAttribute>(
            Attribute.GetCustomAttribute(typeof(JsonElementRegistration), typeof(CollectionDefinitionAttribute)));

        Assert.True(definition.DisableParallelization);

        string[] sharing = ["JsonReadByDefaultTests", "TextTypeTests", "FrontDocumentationTests", "JsonDocumentationTests", "MapperObjectRoutingTests"];
        Type[] types = [.. typeof(JsonElementRegistration).Assembly.GetTypes().Where(type => !type.IsNested && sharing.Contains(type.Name))];

        Assert.Equal(sharing.Length, types.Length);
        Assert.All(types, type => Assert.Contains(type.GetCustomAttributesData(),
            data => data.AttributeType == typeof(CollectionAttribute) && Equals(data.ConstructorArguments[0].Value, "JsonElementRegistration")));
    }
}
