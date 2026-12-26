using System.Reflection;

namespace IsomerAce;

/// <summary>
/// Data, and what reads it: what <see cref="Mapper{TTarget}"/> reads objects from when it is handed one.
/// <c>Json.From(text)</c> and <c>Csv.File(path)</c> are inputs.
/// </summary>
/// <remarks>
/// <para>
/// An input says where the data is and which source reads it, and nothing else: it is opened when
/// it is read and closed when that is done. <see cref="Mapper{TTarget}"/> calls the member of the
/// same name: <c>Mapper&lt;T&gt;.Map(input)</c> calls <see cref="Map{T}"/>, <c>Stream</c> calls
/// <see cref="Stream{T}"/>, and so on. A struct is passed without being boxed: the call is compiled
/// for the type of the input.
/// </para>
/// <para>
/// An input of your own implements each member by opening its data, reading it with its source,
/// and closing what it opened, also when the read fails. What it opens is its own; a reader or a
/// stream the caller handed it stays open unless the caller said otherwise.
/// </para>
/// </remarks>
public interface IInput
{
    /// <summary>The one object the data holds; <c>default</c> where it holds a null.</summary>
    /// <typeparam name="T">What is made.</typeparam>
    T Map<T>();

    /// <summary>An object for each item the data holds.</summary>
    /// <typeparam name="T">What is made.</typeparam>
    List<T> MapAll<T>();

    /// <summary>
    /// As <see cref="MapAll{T}"/>, handing each object out as it is read. The data is opened at the
    /// first <c>MoveNext</c> and closed when the enumeration ends or is left.
    /// </summary>
    /// <typeparam name="T">What is made.</typeparam>
    IEnumerable<T> Stream<T>();

    /// <summary>As <see cref="MapAll{T}"/>, reading without blocking where the data can be read so.</summary>
    /// <typeparam name="T">What is made.</typeparam>
    /// <param name="cancellationToken">Stops the reading.</param>
    Task<List<T>> MapAllAsync<T>(CancellationToken cancellationToken);

    /// <summary>As <see cref="Stream{T}"/>, reading without blocking where the data can be read so.</summary>
    /// <typeparam name="T">What is made.</typeparam>
    /// <param name="cancellationToken">Stops the reading.</param>
    IAsyncEnumerable<T> StreamAsync<T>(CancellationToken cancellationToken);
}

/// <summary>Inputs, as <see cref="Mapper{TTarget}"/> sees them: each verb calls the input's member of the same name.</summary>
internal sealed class InputKind : SourceKind
{
    public override string Name => "an input";

    public override bool Handles(Type sourceType) => typeof(IInput).IsAssignableFrom(sourceType);

    public override Func<TSource, TTarget> One<TSource, TTarget>() => Bind<Func<TSource, TTarget>>(nameof(MapOne), typeof(TSource), typeof(TTarget));

    public override Action<TSource, TTarget> Fill<TSource, TTarget>()
        => (_, _) => throw new InvalidOperationException("An input is read into new objects. Map it without a target.");

    public override Func<TSource, List<TTarget>> Many<TSource, TTarget>()
        => Bind<Func<TSource, List<TTarget>>>(nameof(MapMany), typeof(TSource), typeof(TTarget));

    public override Func<TSource, CancellationToken, Task<List<TTarget>>> ManyAsync<TSource, TTarget>()
        => Bind<Func<TSource, CancellationToken, Task<List<TTarget>>>>(nameof(MapManyAsync), typeof(TSource), typeof(TTarget));

    public override Func<TSource, IEnumerable<TTarget>> Stream<TSource, TTarget>()
        => Bind<Func<TSource, IEnumerable<TTarget>>>(nameof(MapStream), typeof(TSource), typeof(TTarget));

    public override Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>> StreamAsync<TSource, TTarget>()
        => Bind<Func<TSource, CancellationToken, IAsyncEnumerable<TTarget>>>(nameof(MapStreamAsync), typeof(TSource), typeof(TTarget));

    public override Func<TSource, TTarget> For<TSource, TTarget>(TSource sample) => One<TSource, TTarget>();

    public override Action<TSource, TWriter, int> WriteOne<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => throw NotWritten();

    public override Func<TSource, TWriter, long> WriteMany<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => throw NotWritten();

    public override WriteAwaited<TSource, TWriter> WriteManyAsync<TSource, TWriter, TName>(WriteTable<TWriter, TName> table) => throw NotWritten();

    public override WriteStart<TSource, TWriter> WriteFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample)
        => throw NotWritten();

    public override WritePlan WritePlanFor<TSource, TWriter, TName>(WriteTable<TWriter, TName> table, TSource sample) => throw NotWritten();

    private static InvalidOperationException NotWritten()
        => new("An input is read through Mapper<T>, not written. Write the objects it gives.");

    /// <summary>The method of this class, made for the input's own type so that a struct is called without being boxed.</summary>
    private static TDelegate Bind<TDelegate>(string method, Type input, Type target) where TDelegate : Delegate
        => typeof(InputKind).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(input, target)
            .CreateDelegate<TDelegate>();

    private static TTarget MapOne<TInput, TTarget>(TInput input) where TInput : IInput
        => input is null ? default! : input.Map<TTarget>();

    private static List<TTarget> MapMany<TInput, TTarget>(TInput input) where TInput : IInput
        => input is null ? throw new ArgumentNullException("sources") : input.MapAll<TTarget>();

    private static Task<List<TTarget>> MapManyAsync<TInput, TTarget>(TInput input, CancellationToken cancellationToken) where TInput : IInput
        => input is null ? throw new ArgumentNullException("sources") : input.MapAllAsync<TTarget>(cancellationToken);

    private static IEnumerable<TTarget> MapStream<TInput, TTarget>(TInput input) where TInput : IInput
        => input is null ? throw new ArgumentNullException("sources") : input.Stream<TTarget>();

    private static IAsyncEnumerable<TTarget> MapStreamAsync<TInput, TTarget>(TInput input, CancellationToken cancellationToken)
        where TInput : IInput
        => input is null ? throw new ArgumentNullException("sources") : input.StreamAsync<TTarget>(cancellationToken);
}
