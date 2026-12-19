using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace IsomerAce;

/// <summary>
/// What one mapping call has made so far, for pairs that preserve references:
/// which target was made for which source object. With it, an object reached
/// twice (a child's parent, from the parent's own list of children) maps to one
/// target, and a graph with a cycle ends.
/// </summary>
/// <remarks>
/// One per thread. It lives from the outermost preserving call to its return:
/// such calls are wrapped in <see cref="Enter"/> and <see cref="Exit"/>.
/// </remarks>
internal static class MapContext
{
    /// <summary>Keep small tables for reuse, but not the storage of an unusually large graph.</summary>
    private const int Keep = 1024;

    /// <summary>A source object and the target type made from it; sources compare by identity.</summary>
    private readonly record struct Key(object Source, Type Target)
    {
        public bool Equals(Key other) => ReferenceEquals(Source, other.Source) && Target == other.Target;

        public override int GetHashCode() => HashCode.Combine(RuntimeHelpers.GetHashCode(Source), Target);
    }

    [ThreadStatic]
    private static Dictionary<Key, object>? _made;

    [ThreadStatic]
    private static int _depth;

    public static void Enter() => _depth++;

    public static void Exit()
    {
        if (--_depth == 0)
        {
            if (_made is { Count: > Keep })
            {
                _made = null;
            }
            else
            {
                _made?.Clear();
            }
        }
    }

    public static bool TryGet<TTarget>(object source, [MaybeNullWhen(false)] out TTarget target) where TTarget : class
    {
        if (_made != null && _made.TryGetValue(new Key(source, typeof(TTarget)), out object? made))
        {
            target = (TTarget)made;
            return true;
        }

        target = null;
        return false;
    }

    public static void Add<TTarget>(object source, TTarget target) where TTarget : class
        => (_made ??= [])[new Key(source, typeof(TTarget))] = target;
}
