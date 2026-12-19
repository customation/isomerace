using System.Reflection;
using BenchmarkDotNet.Attributes;

namespace IsomerAce.Benchmarks;

/// <summary>Small calls after a large preserving call, and the allocation tradeoff of repeating large calls.</summary>
[MemoryDiagnoser]
public class ReferenceRetentionBenchmarks
{
    [Params(1000, 100000)]
    public int LargeCount { get; set; }

    public sealed class Source { public int Id { get; set; } }
    public sealed class Result { public int Id { get; set; } }
    private Source[] _large = [];
    private readonly Source _small = new() { Id = 7 };

    [GlobalSetup]
    public void Setup()
    {
        Mapper<Source, Result>.Configure(map => map.PreserveReferences());
        _large = [.. Enumerable.Range(0, LargeCount).Select(i => new Source { Id = i })];
        var repeated = Mapper<Source, Result>.MapAll(new[] { _small, _small });
        if (!ReferenceEquals(repeated[0], repeated[1])) throw new InvalidOperationException("References differ.");
    }

    [IterationSetup(Target = nameof(SmallAfterLarge))]
    public void PrimeLarge() => _ = Mapper<Source, Result>.MapAll(_large);

    [Benchmark(OperationsPerInvoke = 128, Description = "Small preserving calls after a large call")]
    public int SmallAfterLarge()
    {
        int sum = 0;
        for (int i = 0; i < 128; i++) sum += Mapper<Source, Result>.Map(_small).Id;
        return sum;
    }

    [Benchmark(Description = "Repeated large preserving calls")]
    public List<Result> Large() => Mapper<Source, Result>.MapAll(_large);

    [GlobalCleanup]
    public void ReportRetention()
    {
        object? made = typeof(Mapper<>).Assembly.GetType("IsomerAce.MapContext")!
            .GetField("_made", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null);
        int capacity = made == null ? 0 : (int)made.GetType().GetMethod("EnsureCapacity")!.Invoke(made, [0])!;
        Console.WriteLine($"Retention diagnostic: {capacity} dictionary slots retained after the workload.");
    }
}
