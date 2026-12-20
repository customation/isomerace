using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// What a struct sequence's count may do: it is read before the enumerator is taken, a count that is far too
/// large is not believed, and a key that is missing or an element type that is nullable is named as it is.
/// </summary>
public sealed class SourceItemSequenceCountTests
{
    /// <summary>The cells of a list, whose count is whatever it is told to be, or throws.</summary>
    internal readonly struct CountedRun(Cell[] items, SequenceCounts counts, int count)
    {
        public int Count => count == int.MinValue ? throw new InvalidOperationException("count boom") : count;

        public CellRun.Enumerator GetEnumerator()
        {
            counts.Opened++;
            return new CellRun.Enumerator(items, counts);
        }
    }

    /// <summary>The entries of a record cell, whose count is whatever it is told to be.</summary>
    internal readonly struct CountedPairs(IReadOnlyList<KeyValuePair<string, Cell>> entries, SequenceCounts counts, int count)
    {
        public int Count => count;

        public CellPairs.Enumerator GetEnumerator()
        {
            counts.Opened++;
            return new CellPairs.Enumerator(entries, counts);
        }
    }

    /// <summary>Entries of which one has no key.</summary>
    internal readonly struct KeylessPairs(Cell value)
    {
        public Enumerator GetEnumerator() => new(value);

        internal struct Enumerator(Cell value) : IEnumerator<KeyValuePair<string, Cell>>
        {
            private int _index = -1;

            public readonly KeyValuePair<string, Cell> Current => new(_index == 0 ? "a" : null!, value);

            readonly object System.Collections.IEnumerator.Current => Current;

            public bool MoveNext() => ++_index < 2;

            public readonly void Reset() => throw new NotSupportedException();

            public readonly void Dispose()
            {
            }
        }
    }

    internal sealed class Holder
    {
        public List<int>? List { get; set; }

        public int[]? Array { get; set; }

        public HashSet<int>? Set { get; set; }

        public Dictionary<string, int>? Counts { get; set; }

        public List<int?>? Maybe { get; set; }

        public Dictionary<string, int?>? MaybeCounts { get; set; }
    }

    private sealed class CountSource : BareCellSource
    {
        public CountSource(int count, SequenceCounts counts)
        {
            Convert<Cell, CountedRun>(cell => new CountedRun(CellReads.Items(cell), counts, count));
            Convert<Cell, CountedPairs>(cell => new CountedPairs(CellReads.Entries(cell), counts, count));
        }
    }

    private sealed class KeylessSource : BareCellSource
    {
        public KeylessSource() => Convert<Cell, KeylessPairs>(static cell => new KeylessPairs(cell));
    }

    private static Cell Ints(params long[] numbers) => Cell.List([.. numbers.Select(Cell.Number)]);

    private static Cell Everything(Cell numbers) => Cell.Record(
        [("list", numbers), ("array", numbers), ("set", numbers), ("counts", Cell.Record([("a", Cell.Number(1)), ("b", Cell.Number(2)), ("c", Cell.Number(3))]))]);

    [Fact]
    public void ACountThatThrowsLeavesNoEnumeratorUndisposed()
    {
        SequenceCounts counts = new();
        CountSource source = new(int.MinValue, counts);

        DataException failure = Assert.Throws<DataException>(() => Mapper<Holder>.Map(source.Item(Everything(Ints(1, 2, 3)))));

        Assert.Contains("count boom", failure.Message);
        Assert.Equal(counts.Opened, counts.Disposed);
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(100_000_000)]
    [InlineData(-7)]
    [InlineData(0)]
    [InlineData(1)]
    public void ACountThatIsWrongOrFarTooLargeStillGivesTheElements(int count)
    {
        SequenceCounts counts = new();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Holder holder = Mapper<Holder>.Map(new CountSource(count, counts).Item(Everything(Ints(1, 2, 3))))!;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal([1, 2, 3], holder.List);
        Assert.Equal([1, 2, 3], holder.Array!);
        Assert.Equal([1, 2, 3], holder.Set!.OrderBy(x => x));
        Assert.Equal(3, holder.Counts!.Count);
        Assert.Equal(counts.Opened, counts.Disposed);
        Assert.True(allocated < 64_000_000, $"allocated {allocated} bytes");
    }

    [Fact]
    public void AnEntryWithoutAKeyIsNamedAsThatAndNotAsAValueThatFailed()
    {
        DataException failure = Assert.Throws<DataException>(
            () => Mapper<Dictionary<string, int>>.Map(new KeylessSource().Item(Cell.Number(1))));

        Assert.Contains("An entry has no key.", failure.Message);
        Assert.DoesNotContain("could not be read as Int32", failure.Message);
    }

    [Fact]
    public void ANullableElementOrValueIsNamedAsTheNullableOfItsType()
    {
        CountSource source = new(-1, new SequenceCounts());

        DataException element = Assert.Throws<DataException>(() => Mapper<Holder>.Map(source.Item(Cell.Record([("maybe", Cell.List(Cell.Text("x")))]))));
        DataException entry = Assert.Throws<DataException>(() => Mapper<Holder>.Map(source.Item(Cell.Record([("maybeCounts", Cell.Record([("a", Cell.Text("x"))]))]))));

        Assert.Contains("The element at index 0 could not be read as Int32?:", element.Message);
        Assert.Contains("The entry 'a' could not be read as Int32?:", entry.Message);
    }
}
