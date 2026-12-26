using System.Collections;
using System.Reflection;

namespace IsomerAce;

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
    /// In order of preference: a member with that name (ignoring case, unless
    /// one is written the same), a member with that name ignoring underscores as well, and a flattened
    /// path, where <c>CustomerName</c> is member <c>Name</c> of member
    /// <c>Customer</c>. Null when there is none.
    /// </summary>
    public static SourcePath? Find(Type type, string name) => Find(type, name, 1);

    private static SourcePath? Find(Type type, string name, int depth)
    {
        List<MemberInfo> members = Readable(type);

        if ((members.Find(member => member.Name == name)
            ?? members.Find(member => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase))) is MemberInfo named)
        {
            return new SourcePath([named], TypeOf(named));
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
                && (IsObject(memberType) || TextTypes.HasParts(memberType))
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
    public static List<MemberInfo> Readable(Type type)
    {
        List<MemberInfo> members = [];

        foreach (PropertyInfo property in Properties(type))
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

    /// <summary>
    /// The public instance properties of <paramref name="type"/>. For a class
    /// or a struct that is what <c>GetProperties</c> gives, inherited ones
    /// included. For an interface <c>GetProperties</c> gives only the
    /// properties the interface declares itself, so those of the interfaces it
    /// inherits, directly or not, follow: the interface's own, then those of
    /// the interfaces it lists, then theirs. Of one name only the nearest is
    /// kept, and between interfaces at the same distance that are not
    /// related to each other the one whose full name comes first in ordinal
    /// order is nearer, so the result does not depend on the order reflection
    /// returns interfaces in.
    /// </summary>
    public static IEnumerable<PropertyInfo> Properties(Type type)
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;

        if (!type.IsInterface)
        {
            return type.GetProperties(Flags);
        }

        List<PropertyInfo> found = [];

        foreach (Type level in NearestFirst(type))
        {
            foreach (PropertyInfo property in level.GetProperties(Flags))
            {
                if (!found.Exists(other => other.Name == property.Name))
                {
                    found.Add(property);
                }
            }
        }

        return found;
    }

    /// <summary>The interface and the interfaces it inherits, by distance from it, ordered by name within a distance.</summary>
    private static List<Type> NearestFirst(Type type)
    {
        List<Type> order = [type];
        List<Type> level = [type];

        while (level.Count > 0)
        {
            List<Type> next = [];

            foreach (Type current in level)
            {
                Type[] inherited = current.GetInterfaces();

                // The interfaces it lists itself: those no other one it inherits already brings in.
                foreach (Type candidate in inherited)
                {
                    if (!order.Contains(candidate)
                        && !next.Contains(candidate)
                        && !Array.Exists(inherited, other => other != candidate && other.GetInterfaces().Contains(candidate)))
                    {
                        next.Add(candidate);
                    }
                }
            }

            next.Sort((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));
            order.AddRange(next);
            level = next;
        }

        return order;
    }

    /// <summary>A name as it is compared when an exact match fails: without its underscores.</summary>
    public static string Loose(string name) => name.Replace("_", "", StringComparison.Ordinal);
}
