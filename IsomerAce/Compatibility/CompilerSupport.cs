#if NETSTANDARD2_0
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// The marker the compiler writes on the setter of an init-only property.
    /// The attribute has no members; the compiler looks the type up by name.
    /// </summary>
    internal static class IsExternalInit
    {
    }

    /// <summary>
    /// Marks a method the compiler runs from the module's static constructor.
    /// The compiler does this by itself; the runtime never reads the attribute.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    internal sealed class ModuleInitializerAttribute : Attribute
    {
    }

    /// <summary>
    /// Asks the compiler to pass the source text of the argument given for
    /// another parameter, so that a check can name it in its message.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter, AllowMultiple = false, Inherited = false)]
    internal sealed class CallerArgumentExpressionAttribute(string parameterName) : Attribute
    {
        public string ParameterName { get; } = parameterName;
    }
}

namespace System.Diagnostics.CodeAnalysis
{
    /// <summary>
    /// Tells the compiler's null analysis that a value is not null after the
    /// method returns, even where its type allows null.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property | AttributeTargets.ReturnValue, Inherited = false)]
    internal sealed class NotNullAttribute : Attribute
    {
    }

    /// <summary>
    /// Tells the compiler's null analysis that an output may be null when the
    /// method returns the given value.
    /// </summary>
    [AttributeUsage(AttributeTargets.Parameter, Inherited = false)]
    internal sealed class MaybeNullWhenAttribute(bool returnValue) : Attribute
    {
        public bool ReturnValue { get; } = returnValue;
    }

    /// <summary>
    /// Lets a method of a struct give a reference to a field of the struct,
    /// which the compiler otherwise takes to end with the call.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Property | AttributeTargets.Parameter, Inherited = false)]
    internal sealed class UnscopedRefAttribute : Attribute
    {
    }
}
#endif
