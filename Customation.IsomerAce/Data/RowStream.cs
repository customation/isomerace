using System.Data.Common;
using System.Runtime.ExceptionServices;

namespace Customation.IsomerAce.Data;

/// <summary>
/// The objects of a reader's rows, taken one row at a time, for results
/// that are handed out as they are read. Where <typeparamref name="T"/> is
/// one row, every row gives an object. Where it is collected from several
/// rows, the rows are folded as they come: the row that begins the next
/// object gives the one before, and <see cref="End"/> gives the last.
/// </summary>
/// <remarks>
/// <code>
/// RowStream&lt;T&gt; rows = RowMappers&lt;T&gt;.Stream(reader);
/// for (rows.Check(); reader.Read(); rows.Check())
/// {
///     if (rows.Row(reader, out T item)) yield return item;
/// }
/// if (rows.End(out T last)) yield return last;
/// </code>
/// The rows of a folded object must come together. An object whose key comes
/// again after it was handed out is an <see cref="InvalidOperationException"/>;
/// to know, the keys of the objects handed out are kept, one per object.
/// A row that fails comes after the object that its key finished: that
/// object is whole and is handed out first, and <see cref="Check"/> throws
/// the failure before another row is read.
/// </remarks>
internal sealed class RowStream<T>
{
    private readonly Func<DbDataReader, T>? _map;
    private readonly Action<DbDataReader, object[]>? _step;
    private readonly object[]? _state;
    private readonly FoldRoots<T>? _roots;
    private ExceptionDispatchInfo? _failure;

    /// <summary>For a result whose every row is an object.</summary>
    public RowStream(Func<DbDataReader, T> map) => _map = map;

    /// <summary>For a result whose rows are folded.</summary>
    public RowStream(CompiledFold<DbDataReader, T> fold)
    {
        _step = fold.Step;
        _state = fold.BeginStream();
        _roots = CompiledFold<DbDataReader, T>.Roots(_state);
    }

    /// <summary>Takes the row the reader is on. True when that gave an object.</summary>
    public bool Row(DbDataReader reader, out T item)
    {
        if (_map != null)
        {
            item = _map(reader);
            return true;
        }

        return Fold(reader, out item);
    }

    /// <summary>When the rows have ended: the object that was being made, if there is one.</summary>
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
    /// Throws what the row before left to be thrown after its object. Called
    /// before each read, so that a failure of the read does not take its place.
    /// </summary>
    public void Check()
    {
        if (_roots == null)
        {
            return;
        }

        // Rows that do not come together are the cause when a row has both faults.
        _roots.Check();
        _failure?.Throw();
    }

    private bool Fold(DbDataReader reader, out T item)
    {
        try
        {
            _step!(reader, _state!);
        }
        catch (Exception failure) when (_roots!.HasFinished)
        {
            // The row is bad, but the object that its key finished is whole: it goes out first.
            _failure = ExceptionDispatchInfo.Capture(failure);
        }

        return _roots!.TryTake(out item);
    }
}
