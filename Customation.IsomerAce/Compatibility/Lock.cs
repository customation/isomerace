#if !NET9_0_OR_GREATER
namespace System.Threading;

/// <summary>
/// The runtime's lock class, where the runtime has none (before .NET 9):
/// an object locked through its monitor. The compiler turns a lock statement
/// on it into <see cref="EnterScope"/> and the scope's Dispose.
/// </summary>
internal sealed class Lock
{
    private readonly object _monitor = new();

    public Scope EnterScope()
    {
        Monitor.Enter(_monitor);
        return new Scope(_monitor);
    }

    public readonly ref struct Scope(object monitor)
    {
        public void Dispose() => Monitor.Exit(monitor);
    }
}
#endif
