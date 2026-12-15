using System.Collections;
using System.Reflection;

namespace Customation.IsomerAce;

/// <summary>
/// Where a mapped value comes from on a source object: one member, or a chain
/// of them (<c>Customer</c> then <c>Name</c>).
/// </summary>
internal sealed record SourcePath(MemberInfo[] Members, Type Type);

/// <summary>Finds the readable member of a source type that a target name refers to.</summary>
internal static class SourceBinding
{
    /// <summary>How many members deep a flattened name may reach.</summary>
    private const int MaxDepth = 4;

    /// <summary>
    /// The path on <paramref name="type"/> that <paramref name="name"/> names.
    /// In order of preference: a member with that name (ignoring case), a
    /// member with that name ignoring underscores as well, and a flattened
    /// path, where <c>CustomerName</c> is member <c>Name</c> of member
    /// <c>Customer</c>. Null when there is none.
    /// </summary>
    public static SourcePath? Find(Type type, string name) => Find(type, name, 1);

    private static SourcePath? Find(Type type, string name, int depth)
    {
        List<MemberInfo> members = Readable(type);

        foreach (MemberInfo member in members)
        {
            if (string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return new SourcePath([member], TypeOf(member));
            }
        }

        string loose = Loose(name);

        foreach (MemberInfo member in members)
        {
            if (string.Equals(Loose(member.Name), loose, StringComparison.OrdinalIgnoreCase))
            {
                return new SourcePath([member], TypeOf(member));
            }
        }

        if (depth >= MaxDepth)
        {
            return null;
        }

        foreach (MemberInfo member in members)
        {
            Type memberType = TypeOf(member);
            string prefix = Loose(member.Name);

            if (loose.Length > prefix.Length
                && loose.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && IsObject(memberType)
                && Find(memberType, loose[prefix.Length..], depth + 1) is SourcePath rest)
            {
                return new SourcePath([member, .. rest.Members], rest.Type);
            }
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="type"/> is an object with members of its own:
    /// not a single value, not nullable, not a collection.
    /// </summary>
    public static bool IsObject(Type type)
        => !TargetBinding.IsScalar(type)
            && Nullable.GetUnderlyingType(type) == null
            && !typeof(IEnumerable).IsAssignableFrom(type);

    public static Type TypeOf(MemberInfo member)
        => member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType;

    /// <summary>Public properties with a public getter, and public fields.</summary>
    private static List<MemberInfo> Readable(Type type)
    {
        List<MemberInfo> members = [];

        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetMethod?.IsPublic == true
                && property.GetIndexParameters().Length == 0
                && !members.Exists(m => m.Name == property.Name))
            {
                members.Add(property);
            }
        }

        members.AddRange(type.GetFields(BindingFlags.Public | BindingFlags.Instance));
        return members;
    }

    /// <summary>A name as it is compared when an exact match fails: without its underscores.</summary>
    public static string Loose(string name) => name.Replace("_", "", StringComparison.Ordinal);
}
