using System.Runtime.CompilerServices;

namespace IsomerAce;

/// <summary>
/// Where <see cref="Mapper.Write{TSource, TResult}"/>, <see cref="Mapper.WriteAll{TSource, TResult}"/>
/// and <see cref="Mapper.WriteAllAsync{TSource, TResult}"/> put what they write, and what they
/// give back: JSON text, a new array of UTF-8, the number of items written to a stream.
/// </summary>
/// <remarks>
/// An output is a target and a place: <c>Json.ToText()</c>, <c>Json.To(stream)</c>,
/// <c>target.To(writer)</c>. Make one of your own by deriving from
/// <see cref="Output{TWriter, TName, TResult}"/>.
/// </remarks>
/// <typeparam name="TResult">What a write gives back.</typeparam>
public abstract class Output<TResult>
{
    private protected Output(object shape) => Shape = shape;

    /// <summary>The same object for every output of one writer, name and result type: what the calls made for a source type are kept by.</summary>
    internal object Shape { get; }

    /// <summary>The calls that write a <typeparamref name="TSource"/> to an output of this shape; made once for each source type and shape.</summary>
    internal abstract OutputCalls<TSource, TResult> MakeCalls<TSource>();
}

/// <summary>
/// An output of your own: it makes or takes a writer of <typeparamref name="TWriter"/> for each call,
/// has the items written to it through the target it was made with, and finishes with the result.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Write"/> is called for <see cref="Mapper.Write{TSource, TResult}"/> and
/// <see cref="Mapper.WriteAll{TSource, TResult}"/>, <see cref="WriteAsync"/> for
/// <see cref="Mapper.WriteAllAsync{TSource, TResult}"/>. Each makes or takes its writer, calls
/// <see cref="Writable{TWriter}.WriteTo"/> or <see cref="Writable{TWriter}.WriteToAsync"/> once,
/// and returns what the call gives back. What the items are, and which method of the target writes
/// them, is decided before; the output does not see the type of the items.
/// </para>
/// <para>
/// One output can serve calls on many threads at once where it keeps nothing of a call in its
/// fields: a writer made inside <see cref="Write"/> is the call's own.
/// </para>
/// </remarks>
/// <typeparam name="TWriter">What the target writes to.</typeparam>
/// <typeparam name="TName">What a name is to the target's puts.</typeparam>
/// <typeparam name="TResult">What a write gives back.</typeparam>
public abstract class Output<TWriter, TName, TResult> : Output<TResult>
{
    // One object for each closed type of this class: every output of it is of one shape.
    private static readonly object OwnShape = new();

    private readonly Target<TWriter, TName> _target;

    /// <summary>For derived classes.</summary>
    /// <param name="target">How values are written.</param>
    /// <exception cref="ArgumentNullException"><paramref name="target"/> is null.</exception>
    protected Output(Target<TWriter, TName> target)
        : base(OwnShape)
    {
        ArgumentNullException.ThrowIfNull(target);
        _target = target;
    }

    /// <summary>
    /// Writes the items of one call: makes or takes a writer, calls <c>items.WriteTo(writer)</c>, and
    /// finishes. What a failure leaves of the writer is for this method to clear away.
    /// </summary>
    /// <param name="items">What is written, for the length of this call only.</param>
    /// <returns>What the call gives back.</returns>
    protected abstract TResult Write(Writable<TWriter> items);

    /// <summary>
    /// As <see cref="Write"/>, for <see cref="Mapper.WriteAllAsync{TSource, TResult}"/>:
    /// calls <c>items.WriteToAsync(writer, cancellationToken)</c> and awaits it.
    /// </summary>
    /// <param name="items">What is written, for the length of this call only.</param>
    /// <param name="cancellationToken">Stops the writing between items.</param>
    /// <returns>What the call gives back.</returns>
    protected abstract Task<TResult> WriteAsync(Writable<TWriter> items, CancellationToken cancellationToken);

    /// <summary>
    /// Called after each item that <see cref="Writable{TWriter}.WriteToAsync"/> has written: the
    /// place to send on what the writer holds, so that a long result does not stay in memory.
    /// The default does nothing.
    /// </summary>
    /// <param name="writer">The writer the item was written to.</param>
    /// <param name="cancellationToken">The token of the call.</param>
    protected virtual ValueTask Written(TWriter writer, CancellationToken cancellationToken) => default;

    internal sealed override OutputCalls<TSource, TResult> MakeCalls<TSource>() => new(Shape, One, Many, ManyAsync);

    private static TResult One<TSource>(Output<TResult> output, TSource item)
    {
        Output<TWriter, TName, TResult> own = (Output<TWriter, TName, TResult>)output;
        OneWritable<TSource, TWriter, TName> items = OneWritable<TSource, TWriter, TName>.Rent(own._target, item);

        try
        {
            return own.Write(items);
        }
        finally
        {
            items.Return();
        }
    }

    private static TResult Many<TSource>(Output<TResult> output, TSource sources)
    {
        Output<TWriter, TName, TResult> own = (Output<TWriter, TName, TResult>)output;
        ManyWritable<TSource, TWriter, TName> items = ManyWritable<TSource, TWriter, TName>.Rent(own._target, sources);

        try
        {
            return own.Write(items);
        }
        finally
        {
            items.Return();
        }
    }

    private static Task<TResult> ManyAsync<TSource>(Output<TResult> output, TSource sources, CancellationToken cancellationToken)
    {
        Output<TWriter, TName, TResult> own = (Output<TWriter, TName, TResult>)output;

        // Not kept for the thread: the call may go on on another one.
        return own.WriteAsync(new ManyWritable<TSource, TWriter, TName>(own._target, sources, own.Written), cancellationToken);
    }
}

/// <summary>
/// What one call of <see cref="Mapper.Write{TSource, TResult}"/>, <see cref="Mapper.WriteAll{TSource, TResult}"/>
/// or <see cref="Mapper.WriteAllAsync{TSource, TResult}"/> writes, with the method of the target that
/// writes it: what an <see cref="Output{TWriter, TName, TResult}"/> is handed. It is valid for the
/// length of that call only: the engine uses it again for the next.
/// </summary>
/// <typeparam name="TWriter">What the target writes to.</typeparam>
public abstract class Writable<TWriter>
{
    private protected Writable()
    {
    }

    /// <summary>
    /// The names of the rows that are written, as the source has them, for an output that writes a header:
    /// null where they are only known when an item is read (dictionaries, items declared as objects).
    /// </summary>
    internal abstract IReadOnlyList<string>? RowNames { get; }

    /// <summary>Writes the item, or every item as a collection without a name, to <paramref name="writer"/>.</summary>
    /// <param name="writer">What to write to.</param>
    /// <returns>How many items were written: 1 for one item.</returns>
    public abstract long WriteTo(TWriter writer);

    /// <summary>
    /// As <see cref="WriteTo"/>, reading a reader or an asynchronous sequence without blocking,
    /// with a call of the output's <c>Written</c> after each item; the elements of a sequence in
    /// memory, the rows of a table and the items of a source get the same call.
    /// </summary>
    /// <param name="writer">What to write to.</param>
    /// <param name="cancellationToken">Stops the writing between items.</param>
    /// <returns>How many items were written.</returns>
    public abstract Task<long> WriteToAsync(TWriter writer, CancellationToken cancellationToken);
}

/// <summary>The calls that write a <typeparamref name="TSource"/> to the outputs of one shape.</summary>
internal sealed class OutputCalls<TSource, TResult>(
    object shape,
    Func<Output<TResult>, TSource, TResult> one,
    Func<Output<TResult>, TSource, TResult> many,
    Func<Output<TResult>, TSource, CancellationToken, Task<TResult>> manyAsync)
{
    // The shapes met with this source type: usually one or two, so a look along the array is the quickest find.
    private static volatile OutputCalls<TSource, TResult>[] _made = [];

    public object Shape { get; } = shape;

    public Func<Output<TResult>, TSource, TResult> One { get; } = one;

    public Func<Output<TResult>, TSource, TResult> Many { get; } = many;

    public Func<Output<TResult>, TSource, CancellationToken, Task<TResult>> ManyAsync { get; } = manyAsync;

    /// <summary>The calls for the shape of <paramref name="output"/>.</summary>
    public static OutputCalls<TSource, TResult> Of(Output<TResult> output)
    {
        foreach (OutputCalls<TSource, TResult> calls in _made)
        {
            if (ReferenceEquals(calls.Shape, output.Shape))
            {
                return calls;
            }
        }

        // Two threads may both make the calls of a new shape; both are equal, and the array keeps one or both.
        OutputCalls<TSource, TResult> made = output.MakeCalls<TSource>();
        _made = [.. _made, made];
        return made;
    }
}

/// <summary>
/// A <see cref="Writable{TWriter}"/> that is kept for each thread, as a call needs one only while it runs: what
/// <see cref="OneWritable{TSource, TWriter, TName}"/> and <see cref="ManyWritable{TSource, TWriter, TName}"/> share.
/// </summary>
/// <typeparam name="TSelf">The class that is kept.</typeparam>
/// <typeparam name="TWriter">What the target writes to.</typeparam>
internal abstract class KeptWritable<TSelf, TWriter> : Writable<TWriter> where TSelf : KeptWritable<TSelf, TWriter>, new()
{
    [ThreadStatic]
    private static TSelf? s_kept;

    // In use by a call: a write inside it (a put that writes of its own) takes a new one.
    private bool _busy;

    /// <summary>The one kept for this thread, or a new one while that is in use; <see cref="Release"/> makes it free again.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected static TSelf Take()
    {
        TSelf? kept = s_kept;

        if (kept is null || kept._busy)
        {
            kept = new TSelf();
            s_kept ??= kept;
        }

        kept._busy = true;
        return kept;
    }

    /// <summary>Makes this free for the next call on the thread; the derived class has let go of what the call wrote.</summary>
    protected void Release() => _busy = false;
}

/// <summary>One item and the target that writes it.</summary>
internal sealed class OneWritable<TSource, TWriter, TName> : KeptWritable<OneWritable<TSource, TWriter, TName>, TWriter>
{
    private Target<TWriter, TName>? _target;
    private TSource _item = default!;

    // The method of the target this last wrote through: a target gives the same one each time.
    private Target<TWriter, TName>? _known;
    private Action<TSource, TWriter, int>? _write;

    /// <summary>The one kept for this thread, or a new one while that is in use, holding the item.</summary>
    public static OneWritable<TSource, TWriter, TName> Rent(Target<TWriter, TName> target, TSource item)
    {
        OneWritable<TSource, TWriter, TName> items = Take();
        items._target = target;
        items._item = item;
        return items;
    }

    internal override IReadOnlyList<string>? RowNames => _target!.RowNames(_item);

    public override long WriteTo(TWriter writer)
    {
        if (!ReferenceEquals(_known, _target))
        {
            _write = _target!.Method<TSource>();
            _known = _target;
        }

        _write!(_item, writer, 0);
        return 1;
    }

    public override Task<long> WriteToAsync(TWriter writer, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(WriteTo(writer));
    }

    /// <summary>Lets go of the item, so that the next call on the thread can use this.</summary>
    public void Return()
    {
        _target = null;
        _item = default!;
        Release();
    }
}

/// <summary>
/// The items of a source that holds many, and the target that writes them: kept for each thread for the calls
/// that do not wait, and made for each call that does.
/// </summary>
internal sealed class ManyWritable<TSource, TWriter, TName> : KeptWritable<ManyWritable<TSource, TWriter, TName>, TWriter>
{
    private Target<TWriter, TName>? _target;
    private TSource _items = default!;
    private Func<TWriter, CancellationToken, ValueTask>? _written;

    /// <summary>For <see cref="KeptWritable{TSelf, TWriter}.Take"/>.</summary>
    public ManyWritable()
    {
    }

    /// <summary>For a call that waits: the items, and what is called after each one written.</summary>
    public ManyWritable(Target<TWriter, TName> target, TSource items, Func<TWriter, CancellationToken, ValueTask> written)
    {
        _target = target;
        _items = items;
        _written = written;
    }

    /// <summary>The one kept for this thread, or a new one while that is in use, holding the items.</summary>
    public static ManyWritable<TSource, TWriter, TName> Rent(Target<TWriter, TName> target, TSource items)
    {
        ManyWritable<TSource, TWriter, TName> kept = Take();
        kept._target = target;
        kept._items = items;
        return kept;
    }

    internal override IReadOnlyList<string>? RowNames => _target!.RowNamesOfMany(_items);

    public override long WriteTo(TWriter writer) => _target!.WriteMany(_items, writer);

    public override Task<long> WriteToAsync(TWriter writer, CancellationToken cancellationToken)
        => _target!.WriteManyAsync(_items, writer, _written ?? NothingWritten, cancellationToken);

    /// <summary>Lets go of the items, so that the next call on the thread can use this.</summary>
    public void Return()
    {
        _target = null;
        _items = default!;
        Release();
    }

    private static ValueTask NothingWritten(TWriter writer, CancellationToken cancellationToken) => default;
}

/// <summary>What <see cref="Target{TWriter, TName}.To"/> gives: the writer of the caller, which is left as it is.</summary>
internal sealed class TargetOutput<TWriter, TName>(Target<TWriter, TName> target, TWriter writer) : Output<TWriter, TName, long>(target)
{
    protected override long Write(Writable<TWriter> items) => items.WriteTo(writer);

    protected override Task<long> WriteAsync(Writable<TWriter> items, CancellationToken cancellationToken)
        => items.WriteToAsync(writer, cancellationToken);
}
