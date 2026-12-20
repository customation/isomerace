using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

namespace IsomerAce;

/// <summary>
/// The objects of items taken one at a time, for results that are handed
/// out as they are read: the rows of a reader, the elements of a sequence, the
/// items of a source. Where the target is one item, every item gives an
/// object. Where it is collected from several, the items are folded as they
/// come: the item that begins the next object gives the one before, and
/// <see cref="End"/> gives the last.
/// </summary>
/// <remarks>
/// The items of a folded object must come together. An object whose key comes
/// again after it was handed out is an <see cref="InvalidOperationException"/>;
/// to know, the keys of the objects handed out are kept, one per object. An
/// item that fails comes after the object that its key finished: that object
/// is whole and is handed out first, and <see cref="Check"/> throws the
/// failure before another item is read.
/// </remarks>
internal sealed class ItemStream<TItem, T>
{
    private Func<TItem, T>? _map;
    private Action<TItem, object[]>? _step;
    private object[]? _state;
    private FoldRoots<T>? _roots;
    private Func<TItem, CompiledFold<TItem, T>?>? _foldOf;
    private ExceptionDispatchInfo? _failure;

    /// <summary>
    /// For items mapped by <paramref name="map"/>, or folded by <paramref name="fold"/>, or folded by the fold
    /// <paramref name="foldOf"/> finds for the first item and else mapped: items that say what they hold only
    /// when looked at.
    /// </summary>
    public ItemStream(Func<TItem, T>? map, CompiledFold<TItem, T>? fold, Func<TItem, CompiledFold<TItem, T>?>? foldOf = null)
    {
        _map = map;
        _foldOf = foldOf;

        if (fold != null)
        {
            Begin(fold);
        }
    }

    /// <summary>Takes one item. True when that gave an object.</summary>
    public bool Item(TItem item, out T result)
    {
        if (_foldOf != null)
        {
            // The first item speaks for all.
            CompiledFold<TItem, T>? fold = item is null ? null : _foldOf(item);
            _foldOf = null;

            if (fold != null)
            {
                Begin(fold);
            }
        }

        if (_step == null)
        {
            result = _map!(item);
            return true;
        }

        try
        {
            _step(item, _state!);
        }
        catch (Exception failure) when (_roots!.HasFinished)
        {
            // The item is bad, but the object that its key finished is whole: it goes out first.
            _failure = ExceptionDispatchInfo.Capture(failure);
        }

        return _roots!.TryTake(out result);
    }

    /// <summary>When the items have ended: the object that was being made, if there is one.</summary>
    public bool End(out T last)
    {
        if (_roots == null)
        {
            last = default!;
            return false;
        }

        Check();
        return _roots.TakeLast(out last);
    }

    /// <summary>
    /// Throws what the item before left to be thrown after its object. Called
    /// before each read, so that a failure of the read does not take its place.
    /// </summary>
    public void Check()
    {
        if (_roots == null)
        {
            return;
        }

        // Items that do not come together are the cause when an item has both faults.
        _roots.Check();
        _failure?.Throw();
    }

    private void Begin(CompiledFold<TItem, T> fold)
    {
        _step = fold.Step;
        _state = fold.BeginStream();
        _roots = CompiledFold<TItem, T>.Roots(_state);
    }
}

/// <summary>The one loop that hands out the objects of items as they are read, and its asynchronous form.</summary>
internal static class Streams
{
    /// <summary>
    /// The objects of <paramref name="items"/>, each handed out as soon as the items
    /// that belong to it have passed. The state of a fold begins with the enumeration.
    /// </summary>
    public static IEnumerable<T> Each<TItem, T>(IEnumerable<TItem> items, Func<TItem, T>? map, CompiledFold<TItem, T>? fold,
        Func<TItem, CompiledFold<TItem, T>?>? foldOf = null)
    {
        ItemStream<TItem, T> stream = new(map, fold, foldOf);
        using IEnumerator<TItem> each = items.GetEnumerator();

        for (stream.Check(); each.MoveNext(); stream.Check())
        {
            if (stream.Item(each.Current, out T item))
            {
                yield return item;
            }
        }

        if (stream.End(out T last))
        {
            yield return last;
        }
    }

    /// <summary>As <see cref="Each"/>, for items that arrive without blocking.</summary>
    public static async IAsyncEnumerable<T> EachAsync<TItem, T>(IAsyncEnumerable<TItem> items, Func<TItem, T>? map,
        CompiledFold<TItem, T>? fold, Func<TItem, CompiledFold<TItem, T>?>? foldOf,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ItemStream<TItem, T> stream = new(map, fold, foldOf);
        IAsyncEnumerator<TItem> each = items.GetAsyncEnumerator(cancellationToken);

        try
        {
            for (stream.Check(); await each.MoveNextAsync().ConfigureAwait(false); stream.Check())
            {
                if (stream.Item(each.Current, out T item))
                {
                    yield return item;
                }
            }

            if (stream.End(out T last))
            {
                yield return last;
            }
        }
        finally
        {
            await each.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>The items of a sequence in memory, handed out as an asynchronous sequence.</summary>
    public static async IAsyncEnumerable<T> Async<T>(IEnumerable<T> items, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (T item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return item;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }
}
