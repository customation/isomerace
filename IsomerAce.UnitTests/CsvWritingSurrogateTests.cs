using System.Data;
using System.Text;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>A text with half of a surrogate pair is no text in any encoding: every CSV output refuses it, awaited and not.</summary>
public sealed class CsvWritingSurrogateTests
{
    public sealed class Item
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    private const char High = '\uD83D';
    private const char Low = '\uDE00';

    private static string Refused(int row, string column, int character, char unit)
        => $"Row {row} has a text in '{column}' that is not valid UTF-16: character {character} of it is U+{(int)unit:X4}, half of a surrogate pair without the other half.";

    private static string RefusedHeader(int character, char unit)
        => $"The header has a name that is not valid UTF-16: character {character} of it is U+{(int)unit:X4}, half of a surrogate pair without the other half.";

    private static CsvOptions Options(Encoding? encoding, params string[] columns) => new() { Encoding = encoding, Columns = columns.Length == 0 ? null : columns };

    /// <summary>What each of the five outputs, awaited and not, says of the items, by output.</summary>
    private static async Task<List<(string Output, string Message)>> Messages<TItems>(TItems items, params string[] columns)
    {
        List<(string, string)> messages = [];
        string path = CsvWritingKit.NewPath();
        await Both("ToText", Csv.ToText(Options(null, columns)));
        await Both("ToUtf8", Csv.ToUtf8(Options(null, columns)));
        await Both("To(buffer)", Csv.To(new CsvWritingKit.BufferWriter(), Options(null, columns)));

        foreach (Encoding? encoding in new[] { null, Encoding.UTF8, Encoding.Unicode, Encoding.GetEncoding("iso-8859-1") })
        {
            await Both($"To(stream) {encoding?.WebName}", Csv.To(new CsvWritingKit.ForwardStream(), Options(encoding, columns)));
            await Both($"ToFile {encoding?.WebName}", Csv.ToFile(path, Options(encoding, columns)));
        }

        Assert.False(File.Exists(path));
        return messages;

        async Task Both<TResult>(string name, Output<TResult> output)
        {
            messages.Add((name, Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(items, output)).Message));
            messages.Add((name + " awaited", (await Assert.ThrowsAsync<InvalidOperationException>(() => Mapper.WriteAllAsync(items, output))).Message));
        }
    }

    private static async Task Refuses<TItems>(string expected, TItems items, params string[] columns)
        => Assert.All(await Messages(items, columns), said => Assert.Equal((said.Output, expected), said));

    [Fact]
    public async Task HalfOfAPairIsRefusedWhereverItIsInTheText()
    {
        foreach ((string text, int character, char unit) in new[]
        {
            ($"a{High}b", 2, High), ($"a{Low}b", 2, Low), ($"{High}", 1, High), ($"{Low}", 1, Low), ($"ab{High}", 3, High), ($"{Low}ab", 1, Low),
            ($"{Low}{High}", 1, Low), ($"{High}{High}{Low}", 1, High), ($"{High}{Low}{Low}", 3, Low), ($"a,\"{High}\"", 4, High),
        })
        {
            await Refuses(Refused(1, "Name", character, unit), new[] { new Item { Id = 1, Name = text } });
            await Refuses(Refused(3, "Name", character, unit), new[] { new Item { Id = 1, Name = "a" }, new Item { Id = 2 }, new Item { Id = 3, Name = text } });
        }
    }

    [Fact]
    public async Task AReaderATableAndDictionariesAreRefusedInTheSameWords()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "a");
        table.Rows.Add(2, $"b{High}");

        await Refuses(Refused(2, "Name", 2, High), table);
        await Refuses(Refused(2, "Name", 2, High), new[] { new Dictionary<string, object?> { ["Name"] = "a" }, new() { ["Name"] = $"b{High}" } });
        Assert.Equal(Refused(2, "Name", 2, High), Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(table.CreateDataReader(), Csv.ToText())).Message);
        Assert.Equal(Refused(1, "Value", 1, High), Assert.Throws<InvalidOperationException>(() => Mapper.Write(new { Value = High }, Csv.ToText())).Message);
    }

    /// <summary>The two halves in two fields are no pair, though they are beside one another without the delimiter.</summary>
    [Fact]
    public async Task ThePairOfTwoFieldsIsNone()
        => await Refuses(Refused(1, "A", 1, High), new[] { new { A = $"{High}", B = $"{Low}" } });

    [Fact]
    public async Task ANameOfTheHeaderIsRefusedToo()
    {
        await Refuses(RefusedHeader(2, High), new[] { new Item { Id = 1, Name = "a" } }, "Id", $"N{High}");
        await Refuses(RefusedHeader(2, Low), Array.Empty<Item>(), "Id", $"N{Low}");
        await Refuses(RefusedHeader(1, High), new[] { new Dictionary<string, int> { [$"{High}"] = 1 } });

        // Without a header there is no name that is written.
        Assert.Equal("1,a\r\n", Mapper.WriteAll(new[] { new Item { Id = 1, Name = "a" } }, Csv.ToText(new CsvOptions { HasHeader = false, Columns = ["Id", $"{High}"] })));
    }

    /// <summary>Around the sizes at which a text is measured, the buffer grows and a stretch is sent, a pair is whole and half of one is refused.</summary>
    [Fact]
    public void TheEndsOfTheBufferHideNothing()
    {
        foreach (int edge in new[] { 1024, 4096, 8192, 16 * 1024 })
        {
            for (int length = edge - 20; length <= edge + 4; length++)
            {
                string text = new('x', length);
                Item[] items = [new() { Id = 1, Name = $"{text}{High}{Low}" }, new() { Id = 2, Name = "b" }];

                foreach ((_, byte[] bytes) in CsvWritingKit.EveryOutput(items, 2, new CsvOptions()))
                {
                    Assert.Equal($"Id,Name\r\n1,{text}{High}{Low}\r\n2,b\r\n", CsvWritingKit.Utf8.GetString(bytes));
                }

                items[1].Name = text + High;
                using MemoryStream stream = new();
                Assert.Equal(Refused(2, "Name", length + 1, High), Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(items, Csv.To(stream))).Message);
                Assert.Equal(Refused(2, "Name", length + 1, High), Assert.Throws<InvalidOperationException>(() => Mapper.WriteAll(items, Csv.ToText())).Message);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileIsLeftForTheHeaderAndTheFirstRowAndDeletedAfterThat(bool awaited)
    {
        string path = CsvWritingKit.NewPath();
        Item good = new() { Id = 1, Name = "a" };
        Item bad = new() { Id = 2, Name = $"a{High}" };

        try
        {
            File.WriteAllText(path, "before");
            await Fails([bad, good], null);
            await Fails([good], ["Id", $"{High}"]);
            Assert.Equal("before", File.ReadAllText(path));

            await Fails([good, bad], null);
            Assert.False(File.Exists(path));
        }
        finally
        {
            File.Delete(path);
        }

        async Task Fails(Item[] items, string[]? columns)
        {
            Output<long> output = Csv.ToFile(path, new CsvOptions { Columns = columns });
            await Assert.ThrowsAsync<InvalidOperationException>(async () => _ = awaited ? await Mapper.WriteAllAsync(items, output) : Mapper.WriteAll(items, output));
        }
    }
}
