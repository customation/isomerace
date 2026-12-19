using System.Data;
using System.Text.Json;
using Writing = IsomerAce.Json.JsonTarget;

namespace IsomerAce.UnitTests;

public sealed class CompilationCacheTests
{
    private sealed class Input { public int Id { get; set; } }
    private sealed class Result { public int Id { get; set; } }
    private sealed class RowResult { public int Id { get; set; } }
    private sealed class CacheResult { public int Id { get; set; } }
    private sealed class Left { public int Id { get; set; } public Right? Right { get; set; } }
    private sealed class Right { public int Id { get; set; } public Left? Left { get; set; } }
    private sealed class LeftDto { public int Id { get; set; } public RightDto? Right { get; set; } }
    private sealed class RightDto { public int Id { get; set; } public LeftDto? Left { get; set; } }

    [Fact]
    public void SimultaneousFirstCallsPublishOneObjectMapper()
    {
        Mapper<Input, Result>.Configure(_ => { });
        Func<Input, Result>[] maps = Together(_ => Mapper<Input, Result>.Compiled);
        Assert.All(maps, map =>
        {
            Assert.Same(maps[0], map);
            Assert.Equal(42, map(new Input { Id = 42 }).Id);
        });
        Mapper<Input, Result>.Configure(map => map.Set(result => result.Id, source => source.Id + 1));
        Assert.NotSame(maps[0], Mapper<Input, Result>.Compiled);
        Assert.Equal(43, Mapper<Input, Result>.Map(new Input { Id = 42 }).Id);
        Assert.Equal(42, maps[0](new Input { Id = 42 }).Id);
    }

    [Fact]
    public void MutuallyRecursivePairsCanCompileFromBothEndsAtOnce()
    {
        Mapper<Left, LeftDto>.Configure(map => map.PreserveReferences());
        Mapper<Right, RightDto>.Configure(map => map.PreserveReferences());
        bool[] results = Together(i =>
        {
            Left left = new() { Id = i };
            Right right = new() { Id = i, Left = left };
            left.Right = right;
            if (i % 2 == 0)
            {
                LeftDto dto = Mapper<Left, LeftDto>.Map(left);
                return ReferenceEquals(dto, dto.Right!.Left);
            }

            RightDto other = Mapper<Right, RightDto>.Map(right);
            return ReferenceEquals(other, other.Left!.Right);
        });
        Assert.All(results, Assert.True);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void SimultaneousShapeMissesShareOneMapperAndWriter(int kind)
    {
        string shape = Guid.NewGuid().ToString("N");
        Writing target = new();
        (Delegate Map, Delegate Write)[] methods = Together(_ =>
        {
            using DataTable table = Table(shape);
            return Methods<RowResult>(table, target, kind);
        });
        Assert.All(methods, method =>
        {
            Assert.Same(methods[0].Map, method.Map);
            Assert.Same(methods[0].Write, method.Write);
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OneNewShapeEvictsOnlyTheOldestAndHeldMethodsStillWork(int kind)
    {
        string prefix = Guid.NewGuid().ToString("N");
        Writing target = new();
        (Delegate Map, Delegate Write)[] methods = new (Delegate, Delegate)[128];
        for (int i = 0; i < methods.Length; i++)
        {
            using DataTable table = Table(prefix + i);
            methods[i] = Methods<CacheResult>(table, target, kind);
        }

        using (DataTable extra = Table(prefix + 128))
        {
            _ = Methods<CacheResult>(extra, target, kind);
        }

        // Check every survivor before asking for the evicted shape (which itself inserts).
        for (int i = 1; i < methods.Length; i++)
        {
            using DataTable table = Table(prefix + i);
            var again = Methods<CacheResult>(table, target, kind);
            Assert.Same(methods[i].Map, again.Map);
            Assert.Same(methods[i].Write, again.Write);
        }

        using DataTable first = Table(prefix + 0);
        var recreated = Methods<CacheResult>(first, target, kind);
        Assert.NotSame(methods[0].Map, recreated.Map);
        Assert.NotSame(methods[0].Write, recreated.Write);
        using var reader = first.CreateDataReader();
        reader.Read();
        object sample = kind == 0 ? first.Rows[0] : kind == 1 ? reader : new Record(reader);
        Assert.Equal(7, ((CacheResult)methods[0].Map.DynamicInvoke(sample)!).Id);
        using MemoryStream output = new();
        using (Utf8JsonWriter writer = new(output))
        {
            methods[0].Write.DynamicInvoke(sample, writer);
        }

        using JsonDocument json = JsonDocument.Parse(output.ToArray());
        Assert.Equal(7, json.RootElement.GetProperty("Id").GetInt32());
    }

    private static (Delegate Map, Delegate Write) Methods<T>(DataTable table, Writing target, int kind)
    {
        if (kind == 0)
        {
            return (Mapper<T>.For(table.Rows[0]), target.For(table.Rows[0]));
        }

        using var reader = table.CreateDataReader();
        if (kind == 1)
        {
            return (Mapper<T>.For(reader), target.For(reader));
        }

        IDataRecord record = new Record(reader);
        return (Mapper<T>.For(record), target.For(record));
    }

    private static DataTable Table(string shape)
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Extra" + shape, typeof(int));
        table.Rows.Add(7, 9);
        return table;
    }

    private static T[] Together<T>(Func<int, T> work)
    {
        const int count = 8;
        using Barrier start = new(count);
        T[] results = new T[count];
        Exception?[] failures = new Exception?[count];
        Thread[] threads = Enumerable.Range(0, count).Select(i => new Thread(() =>
        {
            try
            {
                if (!start.SignalAndWait(TimeSpan.FromSeconds(30)))
                {
                    throw new TimeoutException("Workers did not start together.");
                }

                results[i] = work(i);
            }
            catch (Exception error)
            {
                failures[i] = error;
            }
        }) { IsBackground = true }).ToArray();
        foreach (Thread thread in threads) thread.Start();
        foreach (Thread thread in threads) Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Compilation did not finish.");
        Assert.All(failures, Assert.Null);
        return results;
    }

    // Keeps the IDataRecord path distinct from the DbDataReader path.
    private sealed class Record(IDataRecord inner) : IDataRecord
    {
        public object this[int i] => inner[i];
        public object this[string name] => inner[name];
        public int FieldCount => inner.FieldCount;
        public bool GetBoolean(int i) => inner.GetBoolean(i);
        public byte GetByte(int i) => inner.GetByte(i);
        public long GetBytes(int i, long at, byte[]? buffer, int offset, int length) => inner.GetBytes(i, at, buffer, offset, length);
        public char GetChar(int i) => inner.GetChar(i);
        public long GetChars(int i, long at, char[]? buffer, int offset, int length) => inner.GetChars(i, at, buffer, offset, length);
        public IDataReader GetData(int i) => inner.GetData(i);
        public string GetDataTypeName(int i) => inner.GetDataTypeName(i);
        public DateTime GetDateTime(int i) => inner.GetDateTime(i);
        public decimal GetDecimal(int i) => inner.GetDecimal(i);
        public double GetDouble(int i) => inner.GetDouble(i);
        public Type GetFieldType(int i) => inner.GetFieldType(i);
        public float GetFloat(int i) => inner.GetFloat(i);
        public Guid GetGuid(int i) => inner.GetGuid(i);
        public short GetInt16(int i) => inner.GetInt16(i);
        public int GetInt32(int i) => inner.GetInt32(i);
        public long GetInt64(int i) => inner.GetInt64(i);
        public string GetName(int i) => inner.GetName(i);
        public int GetOrdinal(string name) => inner.GetOrdinal(name);
        public string GetString(int i) => inner.GetString(i);
        public object GetValue(int i) => inner.GetValue(i);
        public int GetValues(object[] values) => inner.GetValues(values);
        public bool IsDBNull(int i) => inner.IsDBNull(i);
    }
}
