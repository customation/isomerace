using System.Reflection;
using System.Text.Json.Serialization;

namespace IsomerAce.Json;

/// <summary>
/// What the attributes of System.Text.Json say about a property or field, for
/// reading and for writing. Only <see cref="JsonPropertyNameAttribute"/> and
/// <see cref="JsonIgnoreAttribute"/> are honoured.
/// </summary>
internal static class JsonAttributes
{
    /// <summary>The name <see cref="JsonPropertyNameAttribute"/> gives the member, as it is; null when it has none.</summary>
    public static string? Name(MemberInfo member) => member.GetCustomAttribute<JsonPropertyNameAttribute>(false)?.Name;

    /// <summary>
    /// Whether <see cref="JsonIgnoreAttribute"/> leaves the member out when reading
    /// (<paramref name="reading"/>) or when writing. No condition, or <c>Always</c>, is
    /// both ways; <c>Never</c>, <c>WhenWritingNull</c> and <c>WhenWritingDefault</c>
    /// leave nothing out, since a value cannot be left out by what it holds;
    /// <c>WhenWriting</c> and <c>WhenReading</c>, where System.Text.Json has them, leave it
    /// out one way. The condition is compared by name, so that a build against a
    /// System.Text.Json that does not have them still compiles.
    /// </summary>
    /// <param name="member">The property or field.</param>
    /// <param name="reading">True for reading, false for writing.</param>
    public static bool Ignored(MemberInfo member, bool reading)
    {
        if (member.GetCustomAttribute<JsonIgnoreAttribute>(false) is not { } ignore)
        {
            return false;
        }

        return ignore.Condition.ToString() switch
        {
            nameof(JsonIgnoreCondition.Always) => true,
            "WhenWriting" => !reading,
            "WhenReading" => reading,
            _ => false,
        };
    }
}
