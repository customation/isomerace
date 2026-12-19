using BenchmarkDotNet.Attributes;

namespace IsomerAce.Benchmarks;

/// <summary>Delegate compilation after configuration, with metadata warm and workers already running.</summary>
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class CompilationBenchmarks
{
    [Params(1, 8)]
    public int Callers { get; set; }

    public sealed class Source { public int Id { get; set; } public string? Name { get; set; } }
    public sealed class WarmSource { public int Id { get; set; } public string? Name { get; set; } }
    public sealed class Result { public int Id { get; set; } public string? Name { get; set; } }

    private Barrier _phase = null!;
    private Thread[] _workers = [];
    private Delegate[] _methods = [];
    private bool _cold;
    private bool _stop;
    private Exception? _failure;

    [GlobalSetup]
    public void Setup()
    {
        if (Mapper<Source, Result>.Map(new Source { Id = 7 }).Id != 7) throw new InvalidOperationException("Mapping differs.");
        _ = Mapper<WarmSource, Result>.Compiled;
        _methods = new Delegate[Callers];
        _phase = new Barrier(Callers + 1);
        _workers = [.. Enumerable.Range(0, Callers).Select(i => new Thread(() =>
        {
            while (true)
            {
                _phase.SignalAndWait();
                if (_stop) return;
                try
                {
                    _methods[i] = _cold ? Mapper<Source, Result>.Compiled : Mapper<WarmSource, Result>.Compiled;
                }
                catch (Exception error)
                {
                    Interlocked.CompareExchange(ref _failure, error, null);
                }
                finally
                {
                    _phase.SignalAndWait();
                }
            }
        }) { IsBackground = true })];
        foreach (Thread worker in _workers) worker.Start();
    }

    [IterationSetup(Target = nameof(Compile))]
    public void ResetMapping() => Mapper<Source, Result>.Configure(_ => { });

    private Delegate Run(bool cold)
    {
        _cold = cold;
        _phase.SignalAndWait();
        _phase.SignalAndWait();
        if (_failure != null) throw new InvalidOperationException("Compilation failed.", _failure);
        return _methods[0];
    }

    [Benchmark(Description = "Compile once for simultaneous callers")]
    public Delegate Compile() => Run(cold: true);

    [Benchmark(Description = "Cached lookup with the same worker coordination")]
    public Delegate Cached() => Run(cold: false);

    [GlobalCleanup]
    public void Cleanup()
    {
        Console.WriteLine($"Compilation diagnostic: {_methods.Distinct(ReferenceEqualityComparer.Instance).Count()} distinct delegates for {Callers} callers.");
        _stop = true;
        _phase.SignalAndWait();
        foreach (Thread worker in _workers) worker.Join();
        _phase.Dispose();
    }
}
