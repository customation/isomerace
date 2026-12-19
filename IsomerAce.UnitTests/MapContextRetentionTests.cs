using System.Collections;
using System.Reflection;

namespace IsomerAce.UnitTests;

public sealed class MapContextRetentionTests
{
    private sealed class Item { public int Id { get; set; } }
    private sealed class Result { public int Id { get; set; } }

    private static readonly FieldInfo Made = typeof(Mapper<>).Assembly.GetType("IsomerAce.MapContext")!
        .GetField("_made", BindingFlags.NonPublic | BindingFlags.Static)!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ALargeCallReleasesItsTableOnSuccessOrFailure(bool fail)
    {
        Mapper<Item, Result>.Configure(map => map.PreserveReferences());
        Item shared = new() { Id = 42 };
        IEnumerable<Item> Items()
        {
            yield return shared;
            for (int i = 0; i < 10000; i++)
            {
                yield return new Item { Id = i };
            }

            yield return shared;
            if (fail)
            {
                throw new IOException("source broke");
            }
        }

        if (fail)
        {
            Assert.Throws<IOException>(() => Mapper<Item, Result>.MapAll(Items()));
        }
        else
        {
            List<Result> result = Mapper<Item, Result>.MapAll(Items());
            Assert.Same(result[0], result[result.Count - 1]);
        }

        Assert.Null(Made.GetValue(null));
        Result next = Mapper<Item, Result>.Map(shared);
        Assert.Equal(42, next.Id);
        object? small = Made.GetValue(null);
        Assert.NotNull(small);
        Assert.Empty((IDictionary)small!);
        Assert.NotSame(next, Mapper<Item, Result>.Map(shared));
        Assert.Same(small, Made.GetValue(null));
    }
}
