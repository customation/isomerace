namespace IsomerAce;

/// <summary>
/// One item of a source that is not registered, with the source that reads it: what
/// <see cref="Source{TItem}.Item"/> gives, for <see cref="Mapper{TTarget}"/> and
/// <see cref="Mapper.Write{TSource, TResult}"/>.
/// </summary>
/// <typeparam name="TItem">What one item is.</typeparam>
public readonly struct SourceItem<TItem>
{
    private readonly Source<TItem>? _source;

    internal SourceItem(Source<TItem> source, TItem item)
    {
        _source = source;
        Item = item;
    }

    internal Source<TItem> Source
        => _source ?? throw new InvalidOperationException("This SourceItem holds no source. Make one with source.Item(item).");

    internal TItem Item { get; }
}

/// <summary>
/// The items of a source that is not registered, with the source that reads them: what
/// <see cref="Source{TItem}.Items"/> gives, for <see cref="Mapper{TTarget}"/> and
/// <see cref="Mapper.WriteAll{TSource, TResult}"/>.
/// </summary>
/// <typeparam name="TItem">What one item is.</typeparam>
public readonly struct SourceItems<TItem>
{
    private readonly Source<TItem>? _source;

    internal SourceItems(Source<TItem> source, IEnumerable<TItem> items)
    {
        _source = source;
        Items = items;
    }

    internal Source<TItem> Source
        => _source ?? throw new InvalidOperationException("This SourceItems holds no source. Make one with source.Items(items).");

    internal IEnumerable<TItem> Items { get; }
}

/// <summary><see cref="SourceItem{TItem}"/>: one item, read and written through its source.</summary>
internal sealed class SourceItemKind : SourceKind
{
    public override string Name => "a source's item";

    public override bool Handles(Type sourceType) => sourceType.IsGenericType && sourceType.GetGenericTypeDefinition() == typeof(SourceItem<>);

    public override Func<TSource, TTarget> One<TSource, TTarget>() => Ways<TSource, TTarget>().One;

    public override Action<TSource, TTarget> Fill<TSource, TTarget>() => Ways<TSource, TTarget>().Fill;

    public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample) => Ways<TSource, TTarget>().One;

    public override Action<TSource, TWriter, int> WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        => Writes<TSource, TWriter, TName>(table).One;

    public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
        => new(Writes<TSource, TWriter, TName>(table).One);

    public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
        => Writes<TSource, TWriter, TName>(table).Plan(sample);

    private static ItemWays<TSource, TTarget> Ways<TSource, TTarget>()
        => (ItemWays<TSource, TTarget>)Activator.CreateInstance(
            typeof(ItemWays<,,>).MakeGenericType(typeof(TSource).GetGenericArguments()[0], typeof(TSource), typeof(TTarget)))!;

    private static ItemWrites<TSource, TWriter> Writes<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        => (ItemWrites<TSource, TWriter>)Activator.CreateInstance(
            typeof(ItemWrites<,,,>).MakeGenericType(typeof(TSource).GetGenericArguments()[0], typeof(TSource), typeof(TWriter), typeof(TName)),
            table.Target)!;
}

/// <summary><see cref="SourceItems{TItem}"/>: many items, read and written through their source.</summary>
internal sealed class SourceItemsKind : SourceKind
{
    public override string Name => "a source's items";

    public override bool Handles(Type sourceType) => sourceType.IsGenericType && sourceType.GetGenericTypeDefinition() == typeof(SourceItems<>);

    public override Func<TSource, TTarget>? One<TSource, TTarget>() => null;

    public override Action<TSource, TTarget>? Fill<TSource, TTarget>() => null;

    public override Func<TSource, List<TTarget>> Many<TSource, TTarget>() => Ways<TSource, TTarget>().Many;

    public override Func<TSource, IEnumerable<TTarget>> Stream<TSource, TTarget>() => Ways<TSource, TTarget>().Stream;

    public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample)
        => throw new InvalidOperationException("A source's items hold many items. Ask for the method with one of them: source.Item(item).");

    public override Action<TSource, TWriter, int>? WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => null;

    public override Func<TSource, TWriter, long> WriteMany<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        => Writes<TSource, TWriter, TName>(table).Many;

    public override WriteAwaited<TSource, TWriter> WriteManyAsync<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        => Writes<TSource, TWriter, TName>(table).ManyAsync;

    public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
        => throw new InvalidOperationException("A source's items hold many items. Ask for the method with one of them: source.Item(item).");

    public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
        => Writes<TSource, TWriter, TName>(table).Plan(sample);

    private static ItemsWays<TSource, TTarget> Ways<TSource, TTarget>()
        => (ItemsWays<TSource, TTarget>)Activator.CreateInstance(
            typeof(ItemsWays<,,>).MakeGenericType(typeof(TSource).GetGenericArguments()[0], typeof(TSource), typeof(TTarget)))!;

    private static ItemsWrites<TSource, TWriter> Writes<TSource, TWriter, TName>(WriteTable<TWriter, TName> table)
        => (ItemsWrites<TSource, TWriter>)Activator.CreateInstance(
            typeof(ItemsWrites<,,,>).MakeGenericType(typeof(TSource).GetGenericArguments()[0], typeof(TSource), typeof(TWriter), typeof(TName)),
            table.Target)!;
}

/// <summary>How the item of a <typeparamref name="TSource"/> becomes a target, made where the item type is known.</summary>
internal abstract class ItemWays<TSource, TTarget>
{
    public abstract Func<TSource, TTarget> One { get; }

    public abstract Action<TSource, TTarget> Fill { get; }
}

/// <summary>How the items of a <typeparamref name="TSource"/> become targets, made where the item type is known.</summary>
internal abstract class ItemsWays<TSource, TTarget>
{
    public abstract Func<TSource, List<TTarget>> Many { get; }

    public abstract Func<TSource, IEnumerable<TTarget>> Stream { get; }
}

/// <summary>How the item of a <typeparamref name="TSource"/> is written at a depth, made where the item type is known.</summary>
internal abstract class ItemWrites<TSource, TWriter>
{
    public abstract Action<TSource, TWriter, int> One { get; }

    public abstract WritePlan Plan(TSource sample);
}

/// <summary>How the items of a <typeparamref name="TSource"/> are written, made where the item type is known.</summary>
internal abstract class ItemsWrites<TSource, TWriter>
{
    public abstract Func<TSource, TWriter, long> Many { get; }

    public abstract WriteAwaited<TSource, TWriter> ManyAsync { get; }

    public abstract WritePlan Plan(TSource sample);
}

internal sealed class ItemWays<TItem, TSource, TTarget> : ItemWays<TSource, TTarget>
{
    public override Func<TSource, TTarget> One
        => (Func<TSource, TTarget>)(object)(Func<SourceItem<TItem>, TTarget>)(item => item.Source.MapItem<TTarget>(item.Item));

    public override Action<TSource, TTarget> Fill
        => (Action<TSource, TTarget>)(object)(Action<SourceItem<TItem>, TTarget>)((item, target) => item.Source.FillItem(item.Item, target));
}

internal sealed class ItemsWays<TItem, TSource, TTarget> : ItemsWays<TSource, TTarget>
{
    public override Func<TSource, List<TTarget>> Many
        => (Func<TSource, List<TTarget>>)(object)(Func<SourceItems<TItem>, List<TTarget>>)(items => items.Source.MapItems<TTarget>(items.Items));

    public override Func<TSource, IEnumerable<TTarget>> Stream
        => (Func<TSource, IEnumerable<TTarget>>)(object)(Func<SourceItems<TItem>, IEnumerable<TTarget>>)(items => items.Source.StreamItems<TTarget>(items.Items));
}

internal sealed class ItemWrites<TItem, TSource, TWriter, TName>(Target<TWriter, TName> target) : ItemWrites<TSource, TWriter>
{
    public override Action<TSource, TWriter, int> One
        => (Action<TSource, TWriter, int>)(object)(Action<SourceItem<TItem>, TWriter, int>)((item, writer, depth)
            => item.Source.StartFor(target).Method(item.Item, writer, depth));

    public override WritePlan Plan(TSource sample) => ((SourceItem<TItem>)(object)sample!).Source.PlanFor(target);
}

internal sealed class ItemsWrites<TItem, TSource, TWriter, TName>(Target<TWriter, TName> target) : ItemsWrites<TSource, TWriter>
{
    public override Func<TSource, TWriter, long> Many
        => (Func<TSource, TWriter, long>)(object)(Func<SourceItems<TItem>, TWriter, long>)((items, writer)
            => target.WriteItems(items.Items, writer, items.Source.StartFor(target).Method));

    public override WriteAwaited<TSource, TWriter> ManyAsync
        => (WriteAwaited<TSource, TWriter>)(object)(WriteAwaited<SourceItems<TItem>, TWriter>)((items, writer, written, cancellationToken)
            => target.WriteItemsAsync(
                Streams.Async(items.Items, cancellationToken), writer, items.Source.StartFor(target).Method, written, cancellationToken));

    public override WritePlan Plan(TSource sample) => ((SourceItems<TItem>)(object)sample!).Source.PlanFor(target);
}
