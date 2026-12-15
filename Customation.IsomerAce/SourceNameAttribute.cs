namespace Customation.IsomerAce;

/// <summary>
/// Names where the value of the property or field it is applied to comes
/// from: a column of a result, a member of a source object, a key of a
/// dictionary.
/// </summary>
/// <remarks>
/// It can be applied more than once: the first name the source has is used.
/// Without a match, the member's own name is used.
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = true)]
public sealed class SourceNameAttribute(string name) : Attribute
{
    /// <summary>The name to look for in the source.</summary>
    public string Name { get; } = name;
}
