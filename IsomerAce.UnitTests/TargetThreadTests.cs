using System.Collections.Concurrent;

namespace IsomerAce.UnitTests;

/// <summary>Many threads writing through one target at once, while its methods are compiled.</summary>
public sealed class TargetThreadTests
{
    private sealed class Leaf
    {
        public int A { get; set; }

        public string? B { get; set; }
    }

    private sealed class Branch
    {
        public int Id { get; set; }

        public Leaf? Leaf { get; set; }

        public List<Leaf> Leaves { get; set; } = [];

        public Dictionary<string, int> Counts { get; set; } = [];

        public object? Any { get; set; }
    }

    private sealed class Other
    {
        public long N { get; set; }

        public Branch? Branch { get; set; }
    }

    private static Branch Sample(int n) => new()
    {
        Id = n,
        Leaf = new Leaf { A = n, B = "b" + n },
        Leaves = [new Leaf { A = n }, new Leaf { A = n + 1 }],
        Counts = new Dictionary<string, int> { ["k" + n] = n },
        Any = new Leaf { A = -n },
    };

    private static string Expected(int n)
        => $"{{\"Id\":{n},\"Leaf\":{{\"A\":{n},\"B\":\"b{n}\"}},\"Leaves\":[{{\"A\":{n},\"B\":null}},{{\"A\":{n + 1},\"B\":null}}],"
            + $"\"Counts\":{{\"k{n}\":{n}}},\"Any\":{{\"A\":{(-n).ToString(System.Globalization.CultureInfo.InvariantCulture)},\"B\":null}}}}";

    [Fact]
    public void ManyThreadsCompilingAndWritingAtOnceAllGetTheRightResult()
    {
        for (int round = 0; round < 5; round++)
        {
            JsonTarget target = new();
            ConcurrentBag<(int N, string Json)> results = [];
            using Barrier start = new(16);

            Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 16 }, thread =>
            {
                start.SignalAndWait();

                for (int i = 0; i < 20; i++)
                {
                    int n = (thread * 20) + i;
                    results.Add((n, target.Json(Sample(n))));
                    string other = target.Json(new Other { N = n, Branch = null });
                    Assert.Equal($"{{\"N\":{n},\"Branch\":null}}", other);
                }
            });

            Assert.Equal(320, results.Count);
            Assert.All(results, result => Assert.Equal(Expected(result.N), result.Json));
        }
    }

    [Fact]
    public void ManyThreadsGetTheSameMethod()
    {
        JsonTarget target = new();
        ConcurrentBag<object> methods = [];
        using Barrier start = new(8);

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
        {
            start.SignalAndWait();
            methods.Add(target.For<Branch>());
        });

        Assert.Single(methods.Distinct());
    }

    [Fact]
    public void ManyThreadsWritingThroughAnUnregisteredSourceAllGetTheRightResult()
    {
        TargetUserSourceThreadSource source = new();
        CsvTarget target = new();
        ConcurrentBag<string> results = [];
        using Barrier start = new(8);

        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, thread =>
        {
            start.SignalAndWait();
            CsvLine line = new();
            source.For(target)($"line {thread}", line);
            results.Add(line.ToString());
        });

        Assert.Equal(Enumerable.Range(0, 8).Select(thread => $"line {thread}\n").OrderBy(text => text, StringComparer.Ordinal), results.OrderBy(text => text, StringComparer.Ordinal));
    }

    private sealed class TargetUserSourceThreadSource : Source<string>
    {
        protected override IReadOnlyList<string>? Names => ["Text"];

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line, "Text");
    }
}
