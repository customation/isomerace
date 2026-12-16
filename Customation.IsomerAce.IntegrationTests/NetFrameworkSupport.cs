#if NETFRAMEWORK
namespace System.Diagnostics.CodeAnalysis
{
    /// <summary>Allows null as an input to a parameter or property whose type does not.</summary>
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Parameter | AttributeTargets.Property, Inherited = false)]
    internal sealed class AllowNullAttribute : Attribute
    {
    }
}

namespace Customation.IsomerAce.IntegrationTests
{
    /// <summary>Members of the framework that the tests call and .NET Framework lacks.</summary>
    internal static class NetFrameworkSupport
    {
        extension(CancellationTokenSource source)
        {
            public Task CancelAsync()
            {
                source.Cancel();
                return Task.CompletedTask;
            }
        }

        extension<T>(IEnumerable<T> source)
        {
            public IOrderedEnumerable<T> Order() => source.OrderBy(static value => value);
        }
    }
}
#endif
