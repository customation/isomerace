namespace IsomerAce.UnitTests;

/// <summary>
/// Items of a source written by a caller, written to a target: through the
/// source, where it is not registered, and through the target where it is.
/// </summary>
public sealed class TargetUserSourceTests
{
    private readonly record struct Field(string Name, int Start, int Width);

    private static readonly Field[] Layout = [new("Id", 0, 4), new("Name", 4, 10), new("Born", 14, 10)];

    private static string Line(string id, string name, string born) => id.PadRight(4) + name.PadRight(10) + born.PadRight(10);

    /// <summary>Fixed-width lines: every field is found by its name and is text; a blank one is missing.</summary>
    private class FixedSource(params Field[] layout) : Source<string>
    {
        protected Field[] Fields => layout;

        public override string Description => "the line's fields";

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                foreach (Field field in layout)
                {
                    if (string.Equals(field.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return Of<Field, string>(Text, field, $"Field '{field.Name}' at {field.Start}").Unless(IsBlank, field);
                    }
                }
            }

            return null;
        }

        private static string Text(string line, Field field) => line.Substring(field.Start, field.Width).Trim();

        private static bool IsBlank(string line, Field field) => Text(line, field).Length == 0;
    }

    /// <summary>The same fields, with their names listed in order.</summary>
    private sealed class NamedFixedSource(params Field[] layout) : FixedSource(layout)
    {
        protected override IReadOnlyList<string>? Names => [.. Fields.Select(column => column.Name)];
    }

    private static readonly string Ada = Line("42", "Ada", "1815-12-10");

    private static readonly string Blank = Line("43", "", "1900-01-02");

    [Fact]
    public void AnItemOfAnUnregisteredSourceIsWrittenValueByValue()
    {
        NamedFixedSource source = new(Layout);
        JsonTarget target = new();

        Assert.Equal("{\"Id\":\"42\",\"Name\":\"Ada\",\"Born\":\"1815-12-10\"}", JsonTarget.Text(writer => Mapper.Write(source.Item(Ada), target.To(writer))));
    }

    [Fact]
    public void AMissingValueIsTheNullPut()
    {
        NamedFixedSource source = new(Layout);
        JsonTarget target = new();

        Assert.Equal("{\"Id\":\"43\",\"Name\":null,\"Born\":\"1900-01-02\"}", JsonTarget.Text(writer => Mapper.Write(source.Item(Blank), target.To(writer))));
    }

    [Fact]
    public void ALineBecomesALineOfAFile()
    {
        NamedFixedSource source = new(Layout);
        CsvTarget target = new();
        CsvLine line = new();

        Mapper.Write(source.Item(Ada), target.To(line));
        Mapper.Write(source.Item(Blank), target.To(line));

        Assert.Equal("42,Ada,1815-12-10\n43,,1900-01-02\n", line.ToString());
    }

    [Fact]
    public void ManyItemsAreACollectionWithoutAName()
    {
        NamedFixedSource source = new(Layout);
        JsonTarget target = new();

        Assert.Equal(
            "[{\"Id\":\"42\",\"Name\":\"Ada\",\"Born\":\"1815-12-10\"},{\"Id\":\"43\",\"Name\":null,\"Born\":\"1900-01-02\"}]",
            JsonTarget.Text(writer => Mapper.WriteAll(source.Items([Ada, Blank]), target.To(writer))));
    }

    [Fact]
    public void ManyItemsWithoutItemsAreOneAfterTheOther()
    {
        NamedFixedSource source = new(Layout);
        CsvTarget target = new();
        CsvLine line = new();

        Mapper.WriteAll(source.Items([Ada, Blank]), target.To(line));

        Assert.Equal("42,Ada,1815-12-10\n43,,1900-01-02\n", line.ToString());
    }

    [Fact]
    public void ManyItemsAreRefusedWithoutThem()
    {
        Assert.Throws<ArgumentNullException>(() => Mapper.WriteAll(new NamedFixedSource(Layout).Items(null!), new CsvTarget().To(new CsvLine())));
    }

    [Fact]
    public void TheMethodForALoopIsTheSameEachTimeAndWritesWhatWriteWrites()
    {
        NamedFixedSource source = new(Layout);
        CsvTarget target = new();

        Action<string, CsvLine> write = source.For(target);

        Assert.Same(write, source.For(target));

        CsvLine line = new();
        write(Ada, line);

        Assert.Equal("42,Ada,1815-12-10\n", line.ToString());
    }

    [Fact]
    public void ASourceWritesThroughManyTargets()
    {
        NamedFixedSource source = new(Layout);
        JsonTarget json = new();

        Assert.Equal("{\"Id\":\"42\",\"Name\":\"Ada\",\"Born\":\"1815-12-10\"}", JsonTarget.Text(writer => source.For(json)(Ada, writer)));
    }

    [Fact]
    public void ANullTargetIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => new NamedFixedSource(Layout).For<CsvLine, string>(null!));
    }

    [Fact]
    public void ASourceWithoutNamesCannotBeWritten()
    {
        FixedSource source = new(Layout);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => source.For(new JsonTarget()));

        Assert.Equal(
            "the line's fields are not known before an item is read, so JsonTarget cannot write them. Give the source its Names.",
            error.Message);
    }

    private sealed class PlainSource : Source<int>
    {
        protected override SourceValue<int>? Find(IReadOnlyList<string> names) => Of(static item => item, "Value");
    }

    [Fact]
    public void ADefaultDescriptionNamesTheItemType()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => new PlainSource().For(new CsvTarget()));

        Assert.Equal(
            "the values of Int32 are not known before an item is read, so CsvTarget cannot write them. Give the source its Names.",
            error.Message);
    }

    private sealed class BrokenSource : Source<string>
    {
        protected override IReadOnlyList<string>? Names => ["Ok", "Boom"];

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => names[0] == "Boom" ? Of<string>(Broken, "Field 'Boom'") : Of(static line => line, "Field 'Ok'");

        protected override Exception Failed(Exception error, string what) => new ArgumentException($"line 7: {what}", error);

        private static string Broken(string line) => throw new FormatException("not readable");
    }

    [Fact]
    public void AFailingReadIsReportedWithWhatWasBeingWritten()
    {
        BrokenSource source = new();

        ArgumentException error = Assert.Throws<ArgumentException>(() => Mapper.Write(source.Item("x"), new CsvTarget().To(new CsvLine())));

        Assert.Equal("line 7: Field 'Boom' could not be written as 'Boom'", error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    private sealed class DefaultFailureSource : Source<string>
    {
        protected override IReadOnlyList<string>? Names => ["Boom"];

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of<string>(Broken, "Field 'Boom'");

        private static string Broken(string line) => throw new FormatException("not readable");
    }

    [Fact]
    public void TheDefaultFailureIsADataException()
    {
        System.Data.DataException error = Assert.Throws<System.Data.DataException>(
            () => Mapper.Write(new DefaultFailureSource().Item("x"), new CsvTarget().To(new CsvLine())));

        Assert.Equal("Field 'Boom' could not be written as 'Boom': not readable", error.Message);
    }

    /// <summary>One item of a registered source: a type of this class's own, since the registry holds for the whole process.</summary>
    public sealed class Entry(int id, string? name)
    {
        public int Id => id;

        public string? Name => name;

        public string Hidden => "not written: the source decides";
    }

    private sealed class EntrySource : Source<Entry>
    {
        protected override IReadOnlyList<string>? Names => ["Id", "Name"];

        protected override SourceValue<Entry>? Find(IReadOnlyList<string> names)
        {
            foreach (string name in names)
            {
                if (string.Equals(name, "Id", StringComparison.OrdinalIgnoreCase))
                {
                    return Of(static entry => entry.Id, "Id");
                }

                if (string.Equals(name, "Name", StringComparison.OrdinalIgnoreCase))
                {
                    return Of(static entry => entry.Name, "Name");
                }
            }

            return null;
        }
    }

    private sealed class Wrapper
    {
        public int Number { get; set; }

        public Entry? Entry { get; set; }
    }

    static TargetUserSourceTests()
    {
        Mapper.AddSource(new EntrySource());
    }

    [Fact]
    public void AnItemOfARegisteredSourceIsWrittenThroughTheTarget()
    {
        Assert.Equal("{\"Id\":1,\"Name\":\"Ada\"}", new JsonTarget().Json(new Entry(1, "Ada")));
        Assert.Equal("1,Ada\n", new CsvTarget().Lines(new Entry(1, "Ada")));
        Assert.Equal("2,\n", new CsvTarget().Lines(new Entry(2, null)));
    }

    [Fact]
    public void ARegisteredSourceSaysWhatIsWritten()
    {
        CsvTarget target = new();

        Assert.Equal(["Id", "Name"], target.Names<Entry>());
        Assert.Empty(target.Unwritten<Entry>());
    }

    [Fact]
    public void ManyItemsOfARegisteredSourceAreACollection()
    {
        Assert.Equal("[{\"Id\":1,\"Name\":null},{\"Id\":2,\"Name\":\"B\"}]",
            new JsonTarget().JsonAll(new List<Entry> { new(1, null), new(2, "B") }));
    }

    [Fact]
    public void AMemberOfARegisteredSourceTypeIsWrittenByItsSourceUnderAName()
    {
        Assert.Equal("{\"Number\":5,\"Entry\":{\"Id\":1,\"Name\":\"Ada\"}}",
            new JsonTarget().Json(new Wrapper { Number = 5, Entry = new Entry(1, "Ada") }));
    }

    [Fact]
    public void AMemberOfARegisteredSourceTypeIsNotFlattenedForItsMembers()
    {
        CsvTarget target = new();

        Assert.Equal("5\n", target.Lines(new Wrapper { Number = 5, Entry = new Entry(1, "Ada") }));
        Assert.Equal(["Wrapper.Entry"], target.Unwritten<Wrapper>());
    }

    /// <summary>An item type that holds items of its own type, read through a source that is not registered.</summary>
    public sealed class Cell(string text, Cell? inner)
    {
        public string Text => text;

        public Cell? Inner => inner;
    }

    private sealed class CellSource : Source<Cell>
    {
        protected override IReadOnlyList<string>? Names => ["Text", "Inner"];

        protected override SourceValue<Cell>? Find(IReadOnlyList<string> names)
            => names[0] == "Text" ? Of(static cell => cell.Text, "Text") : Of(static cell => cell.Inner, "Inner");
    }

    [Fact]
    public void AnObjectOfTheItemTypeInsideAnItemIsReadThroughTheSameSource()
    {
        CellSource source = new();
        JsonTarget target = new();
        Cell cell = new("a", new Cell("b", new Cell("c", null)));

        Assert.Equal(
            "{\"Text\":\"a\",\"Inner\":{\"Text\":\"b\",\"Inner\":{\"Text\":\"c\",\"Inner\":null}}}",
            JsonTarget.Text(writer => Mapper.Write(source.Item(cell), target.To(writer))));
    }

    [Fact]
    public void ASingleValueOfTheItemTypeGoesThroughTheRulesForSingleValues()
    {
        NamedFixedSource source = new(Layout);
        DictionaryTarget target = new();
        Cursor cursor = new();

        Mapper.Write(source.Item(Ada), target.To(cursor));

        Dictionary<string, object?> made = (Dictionary<string, object?>)cursor.Result!;

        Assert.Equal("42", made["Id"]);
        Assert.Equal("Ada", made["Name"]);
        Assert.Equal("1815-12-10", made["Born"]);
    }

    [Fact]
    public void ASingleValueOfTheItemTypeWithoutAPutThatTakesItSaysSo()
    {
        NamedFixedSource source = new(Layout);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper.Write(source.Item(Ada), new ChosenTarget("int").To(new System.Text.StringBuilder())));

        Assert.Contains("cannot be written by ChosenTarget: it has no Put for String", error.Message);
    }
}
