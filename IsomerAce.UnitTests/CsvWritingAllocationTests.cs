#if NET
using System.Buffers;
using System.Data;
using System.Runtime.ExceptionServices;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>What writing CSV allocates: something for the call, and nothing for a row.</summary>
public sealed class CsvWritingAllocationTests
{
    public sealed class Item
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public decimal Price { get; set; }

        public double Score { get; set; }

        public DateTime Created { get; set; }

        public DateTimeOffset Seen { get; set; }

        public DateOnly Day { get; set; }

        public TimeSpan Length { get; set; }

        public bool Active { get; set; }

        public Guid Key { get; set; }

        public int? Rank { get; set; }

        public Level Level { get; set; }

        public Rights Rights { get; set; }

        public Half Half { get; set; }

        public Int128 Large { get; set; }

        public UInt128 Larger { get; set; }

        public nint Native { get; set; }
    }

    public enum Level
    {
        Low,
        High,
    }

    [Flags]
    public enum Rights
    {
        Read = 1,
        Write = 2,
        Delete = 4,
    }

    private static List<Item> Items(int count)
        => [.. Enumerable.Range(1, count).Select(i => new Item
        {
            Id = i,
            Name = i % 10 == 0 ? $"Smith, \"{i}\" & Sons" : $"Customer {i}",
            Price = i / 100m,
            Score = i / 7.0,
            Created = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(i),
            Seen = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(1)).AddTicks(i),
            Day = new DateOnly(2026, 1, 1).AddDays(i % 1000),
            Length = TimeSpan.FromSeconds(i),
            Active = i % 3 == 0,
            Key = Guid.NewGuid(),
            Rank = i % 4 == 0 ? null : i,
            Level = (Level)(i % 3),
            Rights = (Rights)(i % 8),
            Half = (Half)(i % 100),
            Large = -i,
            Larger = (UInt128)i,
            Native = i,
        })];

    /// <summary>
    /// What one call of the action allocates on a thread of its own: the smallest count of several calls, made after calls
    /// that compile the methods and grow the buffers. The count of a thread can hold more than the call made, after a
    /// collection in the middle of it; it never holds less.
    /// </summary>
    private static long Allocated(Action action)
    {
        long smallest = long.MaxValue;
        ExceptionDispatchInfo? failure = null;

        Thread thread = new(() =>
        {
            try
            {
                for (int i = 0; i < 25; i++)
                {
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    action();
                    smallest = Math.Min(smallest, GC.GetAllocatedBytesForCurrentThread() - before);
                }
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
            }
        });

        thread.Start();
        thread.Join();
        failure?.Throw();
        return smallest;
    }

    private static void NothingForARow(Action<List<Item>> write) => NothingForARow(Items, write);

    private static void NothingForARow<TItems>(Func<int, TItems> items, Action<TItems> write)
    {
        TItems few = items(500);
        TItems many = items(5_000);
        long first = Allocated(() => write(few));
        long second = Allocated(() => write(many));

        // A tenth of a byte for each of the rows between the two would show here; what is left is noise of the count.
        Assert.True(second <= first + 256, $"500 rows: {first} bytes, 5,000 rows: {second} bytes");
    }

    [Fact]
    public void ARowToAStreamAllocatesNothing() => NothingForARow(items => Mapper.WriteAll(items, Csv.To(Stream.Null)));

    [Fact]
    public void ARowToAStreamInAnotherEncodingAllocatesNothing()
    {
        CsvOptions options = new() { Encoding = System.Text.Encoding.Unicode };
        NothingForARow(items => Mapper.WriteAll(items, Csv.To(Stream.Null, options)));
    }

    [Fact]
    public void ARowToABufferWriterAllocatesNothing()
    {
        ArrayBufferWriter<byte> buffer = new(4 * 1024 * 1024);
        NothingForARow(items =>
        {
            buffer.Clear();
            Mapper.WriteAll(items, Csv.To(buffer));
        });
    }

    [Fact]
    public void ARowOfAListToAStreamThatIsAwaitedAllocatesNothing()
        => NothingForARow(items => Assert.True(Mapper.WriteAllAsync(items, Csv.To(Stream.Null)).IsCompletedSuccessfully));

    [Fact]
    public void ARowOfAnAsynchronousSequenceAllocatesNothing()
        => NothingForARow(items => Assert.True(Mapper.WriteAllAsync(new Sequence(items), Csv.To(Stream.Null)).IsCompletedSuccessfully));

    /// <summary>The reader of a table boxes each number and date it hands out, so what it allocates by itself is taken away.</summary>
    [Fact]
    public void ARowOfAReaderAllocatesNoMoreThanTheReaderDoes()
    {
        DataTable few = Table(500);
        DataTable many = Table(5_000);
        long first = Allocated(() => Write(few)) - Allocated(() => Read(few));
        long second = Allocated(() => Write(many)) - Allocated(() => Read(many));
        Assert.True(second <= first + 256, $"500 rows: {first} bytes, 5,000 rows: {second} bytes");

        static void Write(DataTable table)
        {
            using DataTableReader reader = table.CreateDataReader();
            Mapper.WriteAll(reader, Csv.To(Stream.Null));
        }

        static void Read(DataTable table)
        {
            using DataTableReader reader = table.CreateDataReader();

            while (reader.Read())
            {
                reader.GetInt32(0);
                reader.GetString(1);
                reader.GetDecimal(2);
                reader.GetDateTime(3);
            }
        }
    }

    [Fact]
    public void ARowOfADictionaryAllocatesNothing()
        => NothingForARow(
            count => Items(count).ConvertAll(item => new Dictionary<string, object?> { ["Id"] = item.Id, ["Name"] = item.Name, ["Level"] = item.Level, ["Day"] = item.Day }),
            rows => Mapper.WriteAll(rows, Csv.To(Stream.Null)));

    /// <summary>Rows whose keys come in another order than the header's, and each in another than the row before.</summary>
    [Fact]
    public void ARowOfADictionaryInAnotherOrderAllocatesNothing()
        => NothingForARow(
            count => Items(count).ConvertAll(item => (item.Id % 3) switch
            {
                0 => new Dictionary<string, object?> { ["Name"] = item.Name, ["Level"] = item.Level, ["Id"] = item.Id },
                1 => new Dictionary<string, object?> { ["Id"] = item.Id, ["Name"] = item.Name, ["Level"] = item.Level },
                _ => new Dictionary<string, object?> { ["Id"] = item.Id, ["Level"] = item.Level, ["Name"] = item.Name },
            }),
            rows => Mapper.WriteAll(rows, Csv.To(Stream.Null)));

    [Fact]
    public void ASingleValueAllocatesNothing()
    {
        CsvOptions options = new() { Columns = ["Id"] };
        NothingForARow(count => Enumerable.Range(1, count).ToList(), rows => Mapper.WriteAll(rows, Csv.To(Stream.Null, options)));
    }

    /// <summary>A number of any size, up to the 127 bits that .NET 8 has digits of without a buffer of its own; beyond them .NET 10 alone.</summary>
    [Fact]
    public void ARowOfBigIntegersAllocatesNothing()
    {
        System.Numerics.BigInteger most = (System.Numerics.BigInteger.One << 127) - 1;
        NothingForARow(
            count => Enumerable.Range(0, count).Select(i => new { Small = (System.Numerics.BigInteger)i, Large = most - i, Least = -most - 1 + i }).ToArray(),
            rows => Mapper.WriteAll(rows, Csv.To(Stream.Null)));

#if NET10_0_OR_GREATER
        NothingForARow(
            count => Enumerable.Range(0, count).Select(i => new { Larger = (most * most) + i, Largest = -System.Numerics.BigInteger.Pow(7, 900) - i }).ToArray(),
            rows => Mapper.WriteAll(rows, Csv.To(Stream.Null)));
#endif
    }

    private static DataTable Table(int count)
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Columns.Add("Price", typeof(decimal));
        table.Columns.Add("Created", typeof(DateTime));

        foreach (Item item in Items(count))
        {
            table.Rows.Add(item.Id, item.Name, item.Price, item.Created);
        }

        return table;
    }

    /// <summary>A list as an asynchronous sequence that is always ready, and allocates nothing for an item.</summary>
    private sealed class Sequence(List<Item> items) : IAsyncEnumerable<Item>, IAsyncEnumerator<Item>
    {
        private int _index = -1;

        public Item Current => items[_index];

        public IAsyncEnumerator<Item> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;

        public ValueTask<bool> MoveNextAsync() => new(++_index < items.Count);

        public ValueTask DisposeAsync() => default;
    }
}
#endif
