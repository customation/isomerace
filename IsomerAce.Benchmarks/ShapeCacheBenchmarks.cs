using System.Data;
using System.Reflection;
using BenchmarkDotNet.Attributes;

namespace IsomerAce.Benchmarks;

/// <summary>A new schema followed by lookups of recent resident schemas, including the capacity boundary.</summary>
[MemoryDiagnoser]
public class ShapeCacheBenchmarks
{
    [Params(1, 16, 128)]
    public int Shapes { get; set; }

    public sealed class Result { public int Id { get; set; } }
    private static readonly FieldInfo Rows = typeof(Mapper<>).Assembly
        .GetType("IsomerAce.Data.RowMappers`1")!.MakeGenericType(typeof(Result))
        .GetField("_rows", BindingFlags.NonPublic | BindingFlags.Static)!;
    private DataTable[] _tables = [];
    private Json.JsonTarget _target = null!;
    private long _generation;

    [GlobalSetup]
    public void Setup()
    {
        _tables = [.. Enumerable.Range(0, Shapes + 1).Select(_ =>
        {
            DataTable table = new();
            table.Columns.Add("Id", typeof(int));
            table.Columns.Add("Extra", typeof(int));
            table.Rows.Add(7, 9);
            return table;
        })];
    }

    [IterationSetup]
    public void Prime()
    {
        // Start at an exact occupancy every iteration, including on older versions
        // whose cache cleared wholesale. This is setup, never measured work.
        Rows.SetValue(null, Array.CreateInstance(Rows.FieldType.GetElementType()!, 0));
        _generation++;
        _target = new();
        for (int i = 0; i < _tables.Length; i++)
        {
            _tables[i].Columns[1].ColumnName = $"Extra{_generation}_{i}";
            if (i < Shapes)
            {
                var map = Mapper<Result>.For(_tables[i].Rows[0]);
                if (map(_tables[i].Rows[0]).Id != 7) throw new InvalidOperationException("Mapping differs.");
                _ = _target.For(_tables[i].Rows[0]);
            }
        }
    }

    [Benchmark(Description = "New row shape, then recent mapper lookups")]
    public Delegate MapAfterNewShape()
    {
        Delegate last = Mapper<Result>.For(_tables[Shapes].Rows[0]);
        for (int i = Math.Max(0, Shapes - 32); i < Shapes; i++)
        {
            last = Mapper<Result>.For(_tables[i].Rows[0]);
        }
        return last;
    }

    [Benchmark(Description = "New row shape, then recent writer lookups")]
    public Delegate WriteAfterNewShape()
    {
        Delegate last = _target.For(_tables[Shapes].Rows[0]);
        for (int i = Math.Max(0, Shapes - 32); i < Shapes; i++)
        {
            last = _target.For(_tables[i].Rows[0]);
        }
        return last;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        foreach (DataTable table in _tables) table.Dispose();
    }
}
