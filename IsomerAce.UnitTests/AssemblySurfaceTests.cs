using System.Reflection;

namespace IsomerAce.UnitTests;

/// <summary>
/// What the library's assembly shows: no type is public inside a type that is not, writing CSV is five members of
/// one class, and the limit on how deep a target writes is an argument of two constructors and nothing else.
/// </summary>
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

    [Fact]
    public void WritingCsvIsFiveMembersOfCsvAndNoTypeOfItsOwn()
    {
        string[] members = [.. typeof(IsomerAce.Data.Csv).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method => $"{Name(method.ReturnType)} {method.Name}({string.Join(", ", method.GetParameters().Select(parameter => $"{Name(parameter.ParameterType)} {parameter.Name}"))})")
            .OrderBy(text => text, StringComparer.Ordinal)];

        Assert.Equal(
            new[]
            {
                "CsvInput File(String path, CsvOptions options)",
                "CsvInput From(Stream stream, CsvOptions options, Boolean leaveOpen)",
                "Output<Byte[]> ToUtf8(CsvOptions options)",
                "Output<Int64> To(IBufferWriter<Byte> utf8, CsvOptions options)",
                "Output<Int64> To(Stream stream, CsvOptions options)",
                "Output<Int64> ToFile(String path, CsvOptions options)",
                "Output<String> ToText(CsvOptions options)",
            },
            members);

        // The types that are seen of CSV, and what the options have.
        Assert.Equal(
            new[] { "Csv", "CsvInput", "CsvOptions", "CsvReader" },
            typeof(Mapper).Assembly.GetExportedTypes().Where(type => type.Name.StartsWith("Csv", StringComparison.Ordinal)).Select(type => type.Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(
            new[] { "Columns", "Delimiter", "Encoding", "HasHeader" },
            typeof(IsomerAce.Data.CsvOptions).GetProperties().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal));

        static string Name(Type type)
            => type.IsGenericType
                ? $"{type.Name.Substring(0, type.Name.IndexOf('`'))}<{string.Join(", ", type.GetGenericArguments().Select(Name))}>"
                : type.Name;
    }

    [Fact]
    public void TheLimitOnDepthIsAnArgumentOfTheConstructorOfATargetAndOfTheJsonTargetAndShowsNowhereElse()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        string[] ofTarget = [.. typeof(Target<,>).GetConstructors(all).Where(Shows).Select(Signature)];
        string[] ofJsonTarget = [.. typeof(IsomerAce.Json.JsonTarget).GetConstructors(all).Where(Shows).Select(Signature).OrderBy(text => text.Length)];

        Assert.Equal(new[] { "family (Func<String, TName> name, Func<String, TName> key = null, Int32 maxDepth = 1000)" }, ofTarget);
        Assert.Equal(
            new[]
            {
                "public ()",
                "public (JsonNamingPolicy naming, Boolean enumNames = False, Boolean omitNulls = False, JavaScriptEncoder encoder = null, Int32 maxDepth = 1000)",
            },
            ofJsonTarget);

        // The number the two constructors show is the one the library has for a target that is given none.
        Assert.Equal(1000, typeof(Mapper).Assembly.GetType("IsomerAce.WriteGuard")!.GetField("DefaultMaxDepth", all)!.GetRawConstantValue());

        // No other member that a caller or a derived class sees takes the limit or tells it.
        string[] named = [.. typeof(Mapper).Assembly.GetTypes()
            .Where(type => type.IsVisible)
            .SelectMany(type => type.GetMembers(all).Where(Shows).SelectMany(member => Names(member).Select(name => $"{type.Name}.{name}")))
            .Where(name => name.IndexOf("maxDepth", StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(name => name, StringComparer.Ordinal)];

        Assert.Equal(new[] { "JsonTarget..ctor(maxDepth)", "Target`2..ctor(maxDepth)" }, named);

        // Whether a caller or a derived class sees the member.
        static bool Shows(MemberInfo member)
            => member switch
            {
                MethodBase method => method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly,
                FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
                PropertyInfo property => property.GetAccessors(nonPublic: true).Any(Shows),
                EventInfo => true,
                _ => false,
            };

        // The name of the member, and of each of its parameters with the member's name in front.
        static IEnumerable<string> Names(MemberInfo member)
            => member is MethodBase method
                ? [method.Name, .. method.GetParameters().Select(parameter => $"{method.Name}({parameter.Name})")]
                : [member.Name];

        static string Signature(ConstructorInfo constructor)
            => $"{(constructor.IsPublic ? "public" : "family")} ({string.Join(", ", constructor.GetParameters().Select(Parameter))})";

        static string Parameter(ParameterInfo parameter)
            => $"{TypeName(parameter.ParameterType)} {parameter.Name}{(parameter.HasDefaultValue ? $" = {parameter.RawDefaultValue ?? "null"}" : "")}";

        static string TypeName(Type type)
            => type.IsGenericType
                ? $"{type.Name.Substring(0, type.Name.IndexOf('`'))}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
                : type.Name;
    }
}
