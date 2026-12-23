using IsomerAce.Data;
using IsomerAce.Json;
using static IsomerAce.UnitTests.FrontKit;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>An input opens what it reads and closes what it opened; what the caller handed in stays the caller's.</summary>
public sealed class InputLifetimeTests : IDisposable
{
    private const string Rows = "Id,Product\n1,a\n2,b\n3,c\n";

    private const string BadRows = "Id,Product\n1,a\nx,b\n3,c\n";

    private readonly List<string> _files = [];

    private string Temp(string text, string extension = ".csv")
    {
        string path = TempFile(text, extension);
        _files.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (string path in _files)
        {
            File.Delete(path);
        }
    }

    // ---- a file -------------------------------------------------------------------------------

    [Fact]
    public void AFileIsClosedAfterMap()
    {
        string path = Temp(Rows);

        Line first = Mapper<Line>.Map(Csv.File(path))!;

        Assert.Equal((1, "a"), (first.Id, first.Product));
        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AFileIsClosedAfterMapAll()
    {
        string path = Temp(Rows);

        Assert.Equal(3, Mapper<Line>.MapAll(Csv.File(path)).Count);
        Assert.True(IsClosed(path));
    }

    [Fact]
    public async Task AFileIsClosedAfterMapAllAsync()
    {
        string path = Temp(Rows);

        Assert.Equal(3, (await Mapper<Line>.MapAllAsync(Csv.File(path))).Count);
        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AFileIsClosedWhenStreamRunsToTheEnd()
    {
        string path = Temp(Rows);

        Assert.Equal(3, Mapper<Line>.Stream(Csv.File(path)).Count());
        Assert.True(IsClosed(path));
    }

    [Fact]
    public async Task AFileIsClosedWhenStreamAsyncRunsToTheEnd()
    {
        string path = Temp(Rows);

        Assert.Equal(3, (await Collect(Mapper<Line>.StreamAsync(Csv.File(path)))).Count);
        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AFileIsOpenedAtTheFirstMoveNextAndClosedWhenTheLoopIsLeft()
    {
        string path = Temp(Rows);

        IEnumerable<Line> lines = Mapper<Line>.Stream(Csv.File(path));

        // Nothing is open before the first object is asked for.
        Assert.True(IsClosed(path));

        foreach (Line line in lines)
        {
            Assert.False(IsClosed(path));
            break;
        }

        Assert.True(IsClosed(path));
    }

    [Fact]
    public async Task AFileIsClosedWhenAsynchronousStreamIsLeftEarly()
    {
        string path = Temp(Rows);

        await foreach (Line line in Mapper<Line>.StreamAsync(Csv.File(path)))
        {
            Assert.False(IsClosed(path));
            break;
        }

        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AnEnumeratorThatIsDisposedBeforeTheFirstMoveNextOpenedNothing()
    {
        string path = Temp(Rows);

        Mapper<Line>.Stream(Csv.File(path)).GetEnumerator().Dispose();

        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AFileIsClosedWhenMappingThrows()
    {
        string path = Temp(BadRows);

        Assert.ThrowsAny<Exception>(() => Mapper<Line>.MapAll(Csv.File(path)));
        Assert.True(IsClosed(path));

        Assert.ThrowsAny<Exception>(() => Mapper<Line>.Stream(Csv.File(path)).ToList());
        Assert.True(IsClosed(path));

        Assert.ThrowsAny<Exception>(() => Mapper<Line>.Map(Csv.File(Temp("Id,Product\nx,b\n"))));
    }

    [Fact]
    public async Task AFileIsClosedWhenMappingThrowsAsynchronously()
    {
        string path = Temp(BadRows);

        await Assert.ThrowsAnyAsync<Exception>(() => Mapper<Line>.MapAllAsync(Csv.File(path)));
        Assert.True(IsClosed(path));

        await Assert.ThrowsAnyAsync<Exception>(() => Collect(Mapper<Line>.StreamAsync(Csv.File(path))));
        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AFileIsClosedWhenThereIsNoRow()
    {
        string path = Temp("Id,Product\n");

        Assert.Null(Mapper<Line>.Map(Csv.File(path)));
        Assert.True(IsClosed(path));

        Assert.Empty(Mapper<Line>.MapAll(Csv.File(path)));
        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AFileThatIsOpenedByTheCallerIsTheCallersToDispose()
    {
        string path = Temp(Rows);

        using (CsvReader reader = Csv.File(path).Open())
        {
            Assert.False(IsClosed(path));
            Assert.Equal(3, Mapper<Line>.MapAll(reader).Count);
            Assert.False(IsClosed(path));
        }

        Assert.True(IsClosed(path));
    }

    // ---- a stream -----------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACsvStreamIsLeftOpenOnlyWhenItWasGivenToBeLeftOpen(bool leaveOpen)
    {
        WatchedStream stream = new(Utf8(Rows).ToArray());

        Assert.Equal(3, Mapper<Line>.MapAll(Csv.From(stream, leaveOpen: leaveOpen)).Count);

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACsvStreamThatIsStreamedIsLeftOpenOnlyWhenItWasGivenToBeLeftOpen(bool leaveOpen)
    {
        WatchedStream stream = new(Utf8(Rows).ToArray());

        Assert.Equal(3, Mapper<Line>.Stream(Csv.From(stream, leaveOpen: leaveOpen)).Count());

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACsvStreamThatIsLeftEarlyIsLeftOpenOnlyWhenItWasGivenToBeLeftOpen(bool leaveOpen)
    {
        WatchedStream stream = new(Utf8(Rows).ToArray());

        foreach (Line line in Mapper<Line>.Stream(Csv.From(stream, leaveOpen: leaveOpen)))
        {
            break;
        }

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACsvStreamThatIsReadAsynchronouslyIsLeftOpenOnlyWhenItWasGivenToBeLeftOpen(bool leaveOpen)
    {
        WatchedStream stream = new(Utf8(Rows).ToArray());

        Assert.Equal(3, (await Mapper<Line>.MapAllAsync(Csv.From(stream, leaveOpen: leaveOpen))).Count);

        Assert.Equal(!leaveOpen, stream.Disposed);
        Assert.Equal(0, stream.SynchronousReads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACsvStreamIsClosedAfterAFailureUnlessItWasGivenToBeLeftOpen(bool leaveOpen)
    {
        WatchedStream stream = new(Utf8(BadRows).ToArray());

        Assert.ThrowsAny<Exception>(() => Mapper<Line>.MapAll(Csv.From(stream, leaveOpen: leaveOpen)));

        Assert.Equal(!leaveOpen, stream.Disposed);
    }

    [Fact]
    public void AJsonStreamIsNeverClosedByTheMapper()
    {
        WatchedStream stream = new(Utf8("""{"id":1,"product":"a"}""").ToArray());
        Assert.Equal(1, Mapper<Line>.Map(Json.From(stream))!.Id);
        Assert.False(stream.Disposed);

        stream = new(Utf8("""[{"id":1},{"id":2}]""").ToArray());
        Assert.Equal(2, Mapper<Line>.MapAll(Json.From(stream)).Count);
        Assert.False(stream.Disposed);

        stream = new(Utf8("""[{"id":1},{"id":2}]""").ToArray());
        Assert.Equal(2, Mapper<Line>.Stream(Json.From(stream)).Count());
        Assert.False(stream.Disposed);
    }

    [Fact]
    public async Task AJsonStreamIsNeverClosedByTheAsynchronousMapper()
    {
        WatchedStream stream = new(Utf8("""[{"id":1},{"id":2}]""").ToArray());

        Assert.Equal(2, (await Mapper<Line>.MapAllAsync(Json.From(stream))).Count);
        Assert.False(stream.Disposed);

        stream = new(Utf8("""[{"id":1},{"id":2}]""").ToArray());
        Assert.Equal(2, (await Collect(Mapper<Line>.StreamAsync(Json.From(stream)))).Count);
        Assert.False(stream.Disposed);
        Assert.Equal(0, stream.SynchronousReads);
    }

    // ---- a JSON file --------------------------------------------------------------------------

    private const string JsonRows = """[{"id":1,"product":"a"},{"id":2,"product":"b"},{"id":3,"product":"c"}]""";

    // The array ends inside its third element.
    private const string BadJsonRows = """[{"id":1,"product":"a"},{"id":2,"product":"b"},{"id":3,""";

    [Fact]
    public void AJsonFileIsReadAndClosedByMapMapAllAndStream()
    {
        string one = Temp("""{"id":1,"product":"a"}""", ".json");
        string many = Temp(JsonRows, ".json");

        Line first = Mapper<Line>.Map(Json.File(one))!;
        Assert.Equal((1, "a"), (first.Id, first.Product));
        Assert.True(IsClosed(one));

        Assert.Equal([1, 2, 3], Mapper<Line>.MapAll(Json.File(many)).Select(line => line.Id));
        Assert.True(IsClosed(many));

        Assert.Equal(["a", "b", "c"], Mapper<Line>.Stream(Json.File(many)).Select(line => line.Product));
        Assert.True(IsClosed(many));

        // One input is read as often as it is asked: each read opens the file anew.
        JsonInput input = Json.File(many);
        Assert.Equal(3, Mapper<Line>.MapAll(input).Count);
        Assert.Equal(3, Mapper<Line>.Stream(input).Count());
    }

    [Fact]
    public async Task AJsonFileIsReadAndClosedByTheAsynchronousForms()
    {
        string path = Temp(JsonRows, ".json");

        Assert.Equal([1, 2, 3], (await Mapper<Line>.MapAllAsync(Json.File(path))).Select(line => line.Id));
        Assert.True(IsClosed(path));

        Assert.Equal([1, 2, 3], (await Collect(Mapper<Line>.StreamAsync(Json.File(path)))).Select(line => line.Id));
        Assert.True(IsClosed(path));
    }

    [Fact]
    public async Task AJsonFileIsOpenedAtTheFirstMoveNextAndClosedWhenTheLoopIsLeft()
    {
        string path = Temp(JsonRows, ".json");

        IEnumerable<Line> lines = Mapper<Line>.Stream(Json.File(path));
        Assert.True(IsClosed(path));

        foreach (Line line in lines)
        {
            Assert.Equal(1, line.Id);
            Assert.False(IsClosed(path));
            break;
        }

        Assert.True(IsClosed(path));

        await foreach (Line line in Mapper<Line>.StreamAsync(Json.File(path)))
        {
            Assert.Equal(1, line.Id);
            Assert.False(IsClosed(path));
            break;
        }

        Assert.True(IsClosed(path));

        Mapper<Line>.Stream(Json.File(path)).GetEnumerator().Dispose();
        Assert.True(IsClosed(path));
    }

    [Fact]
    public async Task AJsonFileIsClosedWhenTheReadFails()
    {
        string path = Temp(BadJsonRows, ".json");

        Assert.ThrowsAny<System.Text.Json.JsonException>(() => Mapper<Line>.MapAll(Json.File(path)));
        Assert.True(IsClosed(path));

        Assert.ThrowsAny<System.Text.Json.JsonException>(() => Mapper<Line>.Map(Json.File(path)));
        Assert.True(IsClosed(path));

        // The elements before the failure are handed out first.
        List<int> seen = [];
        Assert.ThrowsAny<System.Text.Json.JsonException>(() =>
        {
            foreach (Line line in Mapper<Line>.Stream(Json.File(path)))
            {
                seen.Add(line.Id);
            }
        });
        Assert.Equal([1, 2], seen);
        Assert.True(IsClosed(path));

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => Mapper<Line>.MapAllAsync(Json.File(path)));
        Assert.True(IsClosed(path));

        await Assert.ThrowsAnyAsync<System.Text.Json.JsonException>(() => Collect(Mapper<Line>.StreamAsync(Json.File(path))));
        Assert.True(IsClosed(path));
    }

    [Fact]
    public async Task AMissingJsonFileIsAFileNotFoundWhereItIsReadAndNotWhereItIsNamed()
    {
        string missing = Path.Combine(Path.GetTempPath(), "isomerace-front-missing-" + Guid.NewGuid().ToString("N") + ".json");

        JsonInput input = Json.File(missing);
        IEnumerable<Line> lines = Mapper<Line>.Stream(input);

        Assert.Throws<FileNotFoundException>(() => Mapper<Line>.Map(input));
        Assert.Throws<FileNotFoundException>(() => Mapper<Line>.MapAll(input));
        Assert.Throws<FileNotFoundException>(() => lines.ToList());
        await Assert.ThrowsAsync<FileNotFoundException>(() => Mapper<Line>.MapAllAsync(input));
        await Assert.ThrowsAsync<FileNotFoundException>(() => Collect(Mapper<Line>.StreamAsync(input)));
    }

    [Fact]
    public void AJsonFileIsReadWithTheSourceItIsGivenAndMayStartWithAByteOrderMark()
    {
        string snake = Temp("""[{"id":4,"product_name":"d"}]""", ".json");
        string marked = Temp("\uFEFF" + JsonRows, ".json");

        Named named = Mapper<Named>.MapAll(Json.File(snake, new JsonSource(System.Text.Json.JsonNamingPolicy.SnakeCaseLower)))[0];

        Assert.Equal((4, "d"), (named.Id, named.ProductName));
        Assert.Equal(3, Mapper<Line>.MapAll(Json.File(marked)).Count);
        Assert.Equal(3, Mapper<Line>.Stream(Json.File(marked)).Count());
    }

    [Fact]
    public void AJsonFileNeedsAPath()
    {
        Assert.Throws<ArgumentNullException>(() => Json.File(null!));
        Assert.Throws<ArgumentException>(() => Json.File(""));
    }

    public sealed class Named
    {
        public int Id { get; set; }

        public string? ProductName { get; set; }
    }

    // ---- what the caller handed in ------------------------------------------------------------

    [Fact]
    public void AReaderThatIsHandedInStaysOpenWhetherItIsMappedOrStreamed()
    {
        string path = Temp(Rows);
        using CsvReader reader = Csv.File(path).Open();

        Assert.Equal(1, Mapper<Line>.Stream(reader).First().Id);

        Assert.False(IsClosed(path));
        Assert.False(reader.IsClosed);
    }

    [Fact]
    public void AnInputThatIsNeverReadOpensNothing()
    {
        string path = Temp(Rows);

        _ = Csv.File(path);
        _ = Mapper<Line>.Stream(Csv.File(path));

        Assert.True(IsClosed(path));
    }

    [Fact]
    public void AMissingFileIsAFileNotFoundWhereItIsReadAndNotWhereItIsNamed()
    {
        string missing = Path.Combine(Path.GetTempPath(), "isomerace-front-missing-" + Guid.NewGuid().ToString("N") + ".csv");

        CsvInput input = Csv.File(missing);

        Assert.Throws<FileNotFoundException>(() => Mapper<Line>.MapAll(input));
        Assert.Throws<FileNotFoundException>(() => Mapper<Line>.Map(input));
        Assert.Throws<FileNotFoundException>(() => Mapper<Line>.Stream(input).ToList());
    }
}
