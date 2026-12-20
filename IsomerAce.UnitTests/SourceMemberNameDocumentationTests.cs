using System.Reflection;

namespace IsomerAce.UnitTests;

/// <summary>The example of "Members by name" in docs/sources.md, as it is written there.</summary>
public sealed class SourceMemberNameDocumentationTests
{
    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class FieldAttribute(string name) : Attribute
    {
        public string Name => name;
    }

    [AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
    public sealed class SkipAttribute : Attribute;

    public sealed class TaggedSource(params string[] keys) : Source<Dictionary<string, string>>
    {
        protected override bool Includes(MemberInfo member) => !member.IsDefined(typeof(SkipAttribute));

        protected override IReadOnlyList<string> NamesOf(MemberInfo member, IReadOnlyList<string> names)
            => member.GetCustomAttribute<FieldAttribute>() is { } field ? [field.Name, .. names] : names;

        protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> names)
            => names.FirstOrDefault(name => keys.Contains(name)) is { } key
                ? Of<string, string>(Read, key, $"Field '{key}'")
                : null;

        private static string Read(Dictionary<string, string> item, string key) => item[key];
    }

    public sealed class Person
    {
        [Field("full_name")] public string? Name { get; set; }

        [Skip] public string? Password { get; set; }
    }

    [Fact]
    public void TheExampleRenamesAndLeavesOutAsTheDocumentSays()
    {
        TaggedSource tagged = new("full_name", "Password");
        Person person = Mapper<Person>.Map(tagged.Item(new() { ["full_name"] = "Ada", ["Password"] = "x" }))!;

        Assert.Equal("Ada", person.Name);
        Assert.Null(person.Password);
    }
}
