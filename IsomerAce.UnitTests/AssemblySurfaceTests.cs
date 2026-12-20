using System.Reflection;

namespace IsomerAce.UnitTests;

/// <summary>What the library's assembly shows: no type is public inside a type that is not.</summary>
public sealed class AssemblySurfaceTests
{
    [Fact]
    public void NoTypeIsPublicInsideATypeThatIsNot()
    {
        IEnumerable<string> hidden = typeof(Mapper).Assembly.GetTypes()
            .Where(type => type.IsNestedPublic && !type.DeclaringType!.IsVisible)

            // What the compiler makes for extension members has a name no code can write.
            .Where(type => !type.Name.StartsWith("<", StringComparison.Ordinal))

            // The lock statement asks for the scope of the lock class to be public: before .NET 9 the library has its own.
            .Where(type => type.FullName != "System.Threading.Lock+Scope")
            .Select(type => type.FullName!);

        Assert.Empty(hidden);
    }
}
