using System.Data;
using System.Text;
using System.Text.Json;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name Json means.
using Json = IsomerAce.Json.Json;
using Writing = IsomerAce.Json.JsonTarget;

public sealed partial class TargetDepthTests
{
    // ---- the limit a target is given when it is made ------------------------------------------

    /// <summary>What the writer holds once <paramref name="item"/> is written through <paramref name="target"/>.</summary>
    private static StringBuilder Written<TSource>(Marking target, TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => Mapper.Write(item, target.To(writer)));
        return writer;
    }

    /// <summary>
    /// What the writer holds once the write of <paramref name="item"/> through <paramref name="target"/> has failed
    /// with the message for a graph that is too deep.
    /// </summary>
    private static StringBuilder Refused<TSource>(Marking target, TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => Fails(() => Mapper.Write(item, target.To(writer))));
        return writer;
    }

    /// <summary>As <see cref="Refused{TSource}(Marking, TSource)"/>, for a failure that passes rows on its way out.</summary>
    private static StringBuilder RefusedInsideARow<TSource>(Marking target, TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => FailsInsideARow(() => Mapper.Write(item, target.To(writer))));
        return writer;
    }

    /// <summary>
    /// As <see cref="Refused{TSource}(Marking, TSource)"/>, for a failure that the source of <paramref name="item"/>
    /// reports for its value <paramref name="name"/>.
    /// </summary>
    private static StringBuilder RefusedReported<TSource>(Marking target, string name, TSource item)
    {
        StringBuilder writer = new();
        OnAWideStack(() => FailsReported(name, name, () => Mapper.Write(item, target.To(writer))));
        return writer;
    }

    /// <summary>
    /// Writes <paramref name="item"/> through <paramref name="target"/>, which fails with the message for a graph
    /// that is too deep, and says how it ended.
    /// </summary>
    private static End Ended<TSource>(Marking target, TSource item)
    {
        StringBuilder writer = new();
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper.Write(item, target.To(writer)));

        Assert.Equal(TooDeep, error.Message);
        return new End(Opened(writer), error.InnerException is InsufficientExecutionStackException);
    }

    /// <summary>
    /// One of the outputs of <see cref="Json"/> that make a writer of their own, as what gives the JSON text
    /// that a write through it wrote.
    /// </summary>
    private abstract class JsonForm
    {
        /// <summary><c>Mapper.Write</c> of one item.</summary>
        public abstract string One<TItem>(Writing target, TItem item);

        /// <summary><c>Mapper.WriteAll</c> of items in memory.</summary>
        public abstract string All<TItem>(Writing target, List<TItem> items);

        /// <summary><c>Mapper.WriteAllAsync</c> of items that are handed out one at a time.</summary>
        public abstract string AllOfAStream<TItem>(Writing target, List<TItem> items);

        /// <summary><c>Mapper.WriteAllAsync</c> of items in memory.</summary>
        public abstract string AllAwaited<TItem>(Writing target, List<TItem> items);
    }

    /// <param name="open">Gives the output for a target, and what turns the result of a write into the text that was written.</param>
    private sealed class JsonForm<TResult>(Func<Writing, (Output<TResult> Output, Func<TResult, string> Text)> open) : JsonForm
    {
        public override string One<TItem>(Writing target, TItem item)
        {
            (Output<TResult> output, Func<TResult, string> text) = open(target);
            return text(Mapper.Write(item, output));
        }

        public override string All<TItem>(Writing target, List<TItem> items)
        {
            (Output<TResult> output, Func<TResult, string> text) = open(target);
            return text(Mapper.WriteAll(items, output));
        }

        public override string AllOfAStream<TItem>(Writing target, List<TItem> items)
        {
            (Output<TResult> output, Func<TResult, string> text) = open(target);
            return text(Mapper.WriteAllAsync(Stream(items), output).GetAwaiter().GetResult());
        }

        public override string AllAwaited<TItem>(Writing target, List<TItem> items)
        {
            (Output<TResult> output, Func<TResult, string> text) = open(target);
            return text(Mapper.WriteAllAsync(items, output).GetAwaiter().GetResult());
        }
    }

    /// <summary>Text, a new array, a stream and a buffer writer: every output whose writer the library makes.</summary>
    private static readonly JsonForm[] JsonForms =
    [
        new JsonForm<string>(target => (Json.ToText(target), text => text)),
        new JsonForm<byte[]>(target => (Json.ToUtf8(target), utf8 => Encoding.UTF8.GetString(utf8))),
        new JsonForm<long>(target =>
        {
            MemoryStream stream = new();
            return (Json.To(stream, target), _ => Encoding.UTF8.GetString(stream.ToArray()));
        }),
        new JsonForm<long>(target =>
        {
            FrontKit.ByteBuffer buffer = new();
            return (Json.To(buffer, target), _ => buffer.Text);
        }),
    ];

    /// <summary>The JSON of <see cref="Chain"/>: objects through a member of their own class, numbered from the outermost.</summary>
    private static string ChainText(int levels, string id = "Id", string next = "Next")
        => string.Concat(Enumerable.Range(1, levels).Select(level => $$"""{"{{id}}":{{level}},"{{next}}":""")) + "null" + new string('}', levels);

    [Fact]
    public void ATargetGivenALimitOfFiveWritesFiveLevelsAndRefusesTheSixth()
    {
        Marking five = new(maxDepth: 5);

        Assert.Equal("{Id=1;Next:{Id=2;Next:{Id=3;Next:{Id=4;Next:{Id=5;}}}}}", Written(five, Chain(5)).ToString());
        Assert.Equal("{Id=1;Next:{Id=2;Next:{Id=3;Next:{Id=4;Next:{Id=5;", Refused(five, Chain(6)).ToString());

        Assert.Equal("[[[[[7;]]]]]", Written(five, Lists(5)).ToString());
        Assert.Equal("[[[[[", Refused(five, Lists(6)).ToString());

        Assert.Equal("[[[[[7;]]]]]", Written(five, Arrays(5)).ToString());
        Assert.Equal("[[[[[", Refused(five, Arrays(6)).ToString());

        Assert.Equal("{x:{x:{x:{x:{x=7;}}}}}", Written(five, Dictionaries(5)).ToString());
        Assert.Equal("{x:{x:{x:{x:{", Refused(five, Dictionaries(6)).ToString());

        // Values declared as object, an item declared as object, a member declared as its base class.
        Assert.Equal("{Value:{Value:{Value:{Value:{Value=7;}}}}}", Written(five, Boxes(5)).ToString());
        Assert.Equal("{Value:{Value:{Value:{Value:{", Refused(five, Boxes(6)).ToString());
        Assert.Equal(5, Opened(Written<object>(five, Chain(5))));
        Assert.Equal(5, Opened(Refused<object>(five, Chain(6))));
        Assert.Equal("{Inner:{Inner:{Inner:{Inner:{}}}}}", Written(five, Circles(5)).ToString());
        Assert.Equal("{Inner:{Inner:{Inner:{Inner:{", Refused(five, Circles(6)).ToString());

        // Levels of different kinds count together.
        Assert.Equal("{Twigs:[{Twigs:[{}]}]}", Written(five, Branches(5)).ToString());
        Assert.Equal("{Twigs:[{Twigs:[{", Refused(five, Branches(6)).ToString());
        Assert.Equal("{Rows:{x:{Rows:{x:{}}}}}", Written(five, Shelves(5)).ToString());
        Assert.Equal("{Rows:{x:{Rows:{x:{", Refused(five, Shelves(6)).ToString());
        Assert.Equal("{Inner:[{x:{Inner:[]}}]}", Written(five, Mixed(5)).ToString());
        Assert.Equal(5, Opened(Refused(five, Mixed(6))));
        Assert.Equal(5, Opened(Refused(five, Mixed(7))));
        Assert.Equal(5, Opened(Refused(five, Mixed(8))));

        // An object of more than 16 values, whose method looks at the stack on every level.
        Assert.Equal(5, Opened(Written(five, Wides(5))));
        Assert.Contains("V16=5;", Written(five, Wides(5)).ToString());

        StringBuilder wide = Refused(five, Wides(6));

        Assert.Equal(5, Opened(wide));
        Assert.DoesNotContain("V16=6;", wide.ToString());
    }

    [Fact]
    public void AGraphThatContainsItselfFailsAfterExactlyAsManyLevelsAsTheLimitOfTheTarget()
    {
        Marking five = new(maxDepth: 5);

        Link link = new() { Id = 1 };
        link.Next = link;

        List<object> list = [];
        list.Add(list);

        object[] array = new object[1];
        array[0] = array;

        Dictionary<string, object> dictionary = [];
        dictionary["x"] = dictionary;

        Box box = new();
        box.Value = new List<object> { new Dictionary<string, object> { ["x"] = box } };

        Seventeen wide = new();
        wide.Next = wide;

        using DataTable table = Table();
        DataRow row = table.Rows.Add(1, DBNull.Value);
        row["Kids"] = new List<object> { row };

        KnotSource source = new();
        Knot knot = new() { Id = 1 };
        knot.Kids = [source.Item(knot)];

        Assert.Equal("{Id=1;Next:{Id=1;Next:{Id=1;Next:{Id=1;Next:{Id=1;", Refused(five, link).ToString());
        Assert.Equal("[[[[[", Refused(five, list).ToString());
        Assert.Equal("[[[[[", Refused(five, array).ToString());
        Assert.Equal("{x:{x:{x:{x:{", Refused(five, dictionary).ToString());
        Assert.Equal("{Value:[{x:{Value:[", Refused(five, box).ToString());
        Assert.Equal("{Items:[[[[", Refused(five, new { Items = list }).ToString());
        Assert.Equal(5, Opened(Refused(five, wide)));
        Assert.Equal("{Id=1;Kids:[{Id=1;Kids:[{Id=1;", RefusedInsideARow(five, row).ToString());
        Assert.Equal("{Id=1;Kids:[{Id=1;Kids:[{Id=1;", RefusedReported(five, "Kids", source.Item(knot)).ToString());
    }

    [Fact]
    public void ATargetGivenALimitOfOneWritesAnItemThatHoldsSingleValuesOnly()
    {
        Marking one = new(maxDepth: 1);

        Assert.Equal("{Id=1;}", Written(one, Chain(1)).ToString());
        Assert.Equal("{Id=1;", Refused(one, Chain(2)).ToString());

        Assert.Equal("[1;2;3;]", Written(one, new List<int> { 1, 2, 3 }).ToString());
        Assert.Equal("[", Refused(one, Lists(2)).ToString());

        Assert.Equal("{x=7;}", Written(one, Dictionaries(1)).ToString());
        Assert.Equal("{", Refused(one, Dictionaries(2)).ToString());

        // A single value is no level.
        Assert.Equal("7;", Written(one, 7).ToString());

        // The collection that WriteAll writes around its items is no level either; a list that is the item is one.
        StringBuilder all = new();

        Assert.Equal(2, Mapper.WriteAll(new List<Link> { Chain(1), Chain(1) }, one.To(all)));
        Assert.Equal("[{Id=1;}{Id=1;}]", all.ToString());
        Assert.Equal("[", Refused(one, new List<Link> { Chain(1) }).ToString());

        StringBuilder refused = new();

        Fails(() => Mapper.WriteAll(new List<Link> { Chain(1), Chain(2) }, one.To(refused)));
        Assert.Equal("[{Id=1;}{Id=1;", refused.ToString());

        Link link = new() { Id = 1 };
        link.Next = link;

        Assert.Equal("{Id=1;", Refused(one, link).ToString());
    }

    [Fact]
    public void ALimitBelowOneIsRefusedWhenTheTargetIsMade()
    {
        foreach (int limit in new[] { 0, -1, int.MinValue })
        {
            ArgumentOutOfRangeException ofTarget = Assert.Throws<ArgumentOutOfRangeException>(() => new Marking(limit));
            ArgumentOutOfRangeException ofJson = Assert.Throws<ArgumentOutOfRangeException>(() => new Writing(null, maxDepth: limit));
            ArgumentOutOfRangeException ofNamedJson = Assert.Throws<ArgumentOutOfRangeException>(
                () => new Writing(JsonNamingPolicy.CamelCase, enumNames: true, omitNulls: true, maxDepth: limit));

            Assert.Equal("maxDepth", ofTarget.ParamName);
            Assert.Equal("maxDepth", ofJson.ParamName);
            Assert.Equal("maxDepth", ofNamedJson.ParamName);
            Assert.Equal(limit, ofTarget.ActualValue);
            Assert.Equal(limit, ofJson.ActualValue);
        }
    }

    [Fact]
    public void ATargetGivenALimitOfFiveThousandWritesFiveThousandLevelsAndRefusesTheNext()
    {
        const int deep = 5_000;
        Marking target = new(maxDepth: deep);

        StringBuilder written = Written(target, Chain(deep));

        Assert.Equal(deep, Opened(written));
        Assert.StartsWith("{Id=1;Next:{Id=2;Next:{Id=3;", written.ToString());
        Assert.EndsWith("Next:{Id=5000;" + new string('}', deep), written.ToString());

        StringBuilder refused = Refused(target, Chain(deep + 1));

        Assert.Equal(deep, Opened(refused));
        Assert.EndsWith("Next:{Id=5000;", refused.ToString());

        Assert.Equal(new string('[', deep) + "7;" + new string(']', deep), Written(target, Lists(deep)).ToString());
        Assert.Equal(new string('[', deep), Refused(target, Lists(deep + 1)).ToString());

        Assert.Equal(deep, Opened(Written(target, Mixed(deep))));
        Assert.Equal(deep, Opened(Refused(target, Mixed(deep + 1))));

        Link link = new() { Id = 1 };
        link.Next = link;

        Assert.Equal(deep, Opened(Refused(target, link)));

        // What the target with no number of its own refuses, this one writes.
        Assert.Equal(Limit, Opened(Refused(Chain(deep))));
    }

    [Fact]
    public void TwoTargetsOfOneClassEachKeepTheLimitTheyWereGiven()
    {
        Marking three = new(maxDepth: 3);
        Marking seven = new(maxDepth: 7);
        KnotSource source = new();
        using DataTable table = Table();

        // In turn, so that a method compiled for the one would be met by the other if they shared any.
        for (int round = 0; round < 3; round++)
        {
            foreach ((Marking target, int limit) in new[] { (three, 3), (seven, 7), (Target, Limit) })
            {
                Assert.Equal(limit, Opened(Written(target, Chain(limit))));
                Assert.Equal(limit, Opened(Refused(target, Chain(limit + 1))));

                Assert.Equal(limit, Opened(Written(target, Lists(limit))));
                Assert.Equal(limit, Opened(Refused(target, Lists(limit + 1))));

                Assert.Equal(limit, Opened(Written(target, Shelves(limit))));
                Assert.Equal(limit, Opened(Refused(target, Shelves(limit + 1))));

                // Values declared as object, and an item declared as one: the method is looked up by the class that is met.
                Assert.Equal(limit, Opened(Written(target, Boxes(limit))));
                Assert.Equal(limit, Opened(Refused(target, Boxes(limit + 1))));
                Assert.Equal(limit, Opened(Written<object>(target, Chain(limit))));
                Assert.Equal(limit, Opened(Refused<object>(target, Chain(limit + 1))));
                Assert.Equal(limit, Opened(Written(target, Mixed(limit))));
                Assert.Equal(limit, Opened(Refused(target, Mixed(limit + 1))));

                // Rows: the method is that of the shape of the table.
                Assert.Equal(limit, Opened(Written(target, Rows(table, limit))));
                Assert.Equal(limit, Opened(RefusedInsideARow(target, Rows(table, limit + 1))));
                Assert.Equal(limit, Opened(Written(target, new Batch { Rows = [Rows(table, limit - 2)] })));
                Assert.Equal(limit, Opened(RefusedInsideARow(target, new Batch { Rows = [Rows(table, limit - 1)] })));

                // A source of one's own: its items inside one another, and its items in the lists of its items.
                Assert.Equal(limit, Opened(Written(target, source.Item(Strand(limit)))));
                Assert.Equal(limit, Opened(RefusedReported(target, "Inner", source.Item(Strand(limit + 1)))));
                Assert.Equal(limit, Opened(Written(target, source.Item(Knots(source, limit)))));
                Assert.Equal(limit, Opened(RefusedReported(target, "Kids", source.Item(Knots(source, limit + 1)))));
            }
        }
    }

    [Fact]
    public void TheMethodsTwoTargetsGiveForALoopOfOnesOwnEachHaveTheLimitOfTheirTarget()
    {
        Marking three = new(maxDepth: 3);
        Marking seven = new(maxDepth: 7);
        KnotSource source = new();
        using DataTable table = RowsOfLists(3, 4, 7, 8);

        Action<Link, StringBuilder> links3 = three.For<Link>();
        Action<Link, StringBuilder> links7 = seven.For<Link>();
        Action<Knot, StringBuilder> knots3 = source.For(three);
        Action<Knot, StringBuilder> knots7 = source.For(seven);
        Action<DataRow, StringBuilder> rows3 = three.For(table.Rows[0]);
        Action<DataRow, StringBuilder> rows7 = seven.For(table.Rows[0]);
        Action<object, StringBuilder> objects3 = three.For<object>(Chain(1));
        Action<object, StringBuilder> objects7 = seven.For<object>(Chain(1));

        Assert.NotSame(links3, links7);
        Assert.NotSame(knots3, knots7);
        Assert.NotSame(rows3, rows7);
        Assert.Same(links3, three.For<Link>());
        Assert.Same(knots7, source.For(seven));

        StringBuilder writer = new();

        for (int round = 0; round < 3; round++)
        {
            writer.Clear();

            links3(Chain(3), writer);
            links7(Chain(7), writer);
            Fails(() => links3(Chain(4), writer));
            Fails(() => links7(Chain(8), writer));
            Assert.Equal(3 + 7 + 3 + 7, Opened(writer));

            writer.Clear();

            knots3(Strand(3), writer);
            knots7(Strand(7), writer);
            FailsReported("Inner", "Inner", () => knots3(Strand(4), writer));
            FailsReported("Inner", "Inner", () => knots7(Strand(8), writer));
            Assert.Equal(3 + 7 + 3 + 7, Opened(writer));

            writer.Clear();

            rows3(table.Rows[0], writer);
            rows7(table.Rows[2], writer);
            FailsInsideARow(() => rows3(table.Rows[1], writer));
            FailsInsideARow(() => rows7(table.Rows[3], writer));
            Assert.Equal(3 + 7 + 3 + 7, Opened(writer));

            writer.Clear();

            objects3(Chain(3), writer);
            objects7(Chain(7), writer);
            Fails(() => objects3(Chain(4), writer));
            Fails(() => objects7(Chain(8), writer));
            Assert.Equal(3 + 7 + 3 + 7, Opened(writer));

            // Each item of WriteAll counts from itself, up to the limit of the target it is written through.
            writer.Clear();

            Assert.Equal(2, Mapper.WriteAll(new List<Link> { Chain(3), Chain(3) }, three.To(writer)));
            Assert.Equal(2, Mapper.WriteAll(new List<Link> { Chain(7), Chain(7) }, seven.To(writer)));
            Fails(() => Mapper.WriteAll(new List<Link> { Chain(4) }, three.To(writer)));
            Fails(() => Mapper.WriteAll(new List<Link> { Chain(8) }, seven.To(writer)));
            Assert.Equal((1 + 6) + (1 + 14) + (1 + 3) + (1 + 7), Opened(writer));

            writer.Clear();

            Assert.Equal(2, Mapper.WriteAll(source.Items([Strand(3), Strand(3)]), three.To(writer)));
            Assert.Equal(2, Mapper.WriteAll(source.Items([Strand(7), Strand(7)]), seven.To(writer)));
            FailsReported("Inner", "Inner", () => Mapper.WriteAll(source.Items([Strand(4)]), three.To(writer)));
            FailsReported("Inner", "Inner", () => Mapper.WriteAll(source.Items([Strand(8)]), seven.To(writer)));
            Assert.Equal((1 + 6) + (1 + 14) + (1 + 3) + (1 + 7), Opened(writer));
        }

        // The rows of a table: four rows of 3, 4, 7 and 8 levels, of which the one target writes the first and the other the first three.
        StringBuilder rows = new();

        FailsInsideARow(() => Mapper.WriteAll(table, three.To(rows)));
        Assert.Equal(1 + 3 + 3, Opened(rows));

        rows.Clear();

        FailsInsideARow(() => Mapper.WriteAll(table, seven.To(rows)));
        Assert.Equal(1 + 3 + 4 + 7 + 7, Opened(rows));
    }

    [Fact]
    public void AJsonTargetGivenALimitWritesThatManyLevelsThroughEveryFormAndRefusesTheNextWithTheSameMessage()
    {
        const int deep = 2_000;
        Writing target = new(null, maxDepth: deep);
        string item = ChainText(deep);

        OnAWideStack(() =>
        {
            foreach (JsonForm form in JsonForms)
            {
                Assert.Equal(item, form.One(target, Chain(deep)));
                Fails(() => form.One(target, Chain(deep + 1)));

                // The array around the items is no level: an item of WriteAll may be as deep as an item of Write.
                Assert.Equal($"[{item},{item}]", form.All(target, [Chain(deep), Chain(deep)]));
                Fails(() => form.All(target, [Chain(3), Chain(deep + 1)]));

                Assert.Equal($"[{item},{item}]", form.AllOfAStream(target, [Chain(deep), Chain(deep)]));
                Fails(() => form.AllOfAStream(target, [Chain(3), Chain(deep + 1)]));

                Assert.Equal($"[{item},{item}]", form.AllAwaited(target, [Chain(deep), Chain(deep)]));
                Fails(() => form.AllAwaited(target, [Chain(3), Chain(deep + 1)]));
            }

            // Arrays and dictionaries are levels as objects are.
            Assert.Equal(new string('[', deep) + "7" + new string(']', deep), Mapper.Write(Lists(deep), Json.ToText(target)));
            Fails(() => Mapper.Write(Lists(deep + 1), Json.ToText(target)));
            Assert.Equal(deep, Mapper.Write(Mixed(deep), Json.ToText(target)).Count(mark => mark is '{' or '['));
            Fails(() => Mapper.Write(Mixed(deep + 1), Json.ToText(target)));

            // The target with no number of its own refuses what this one writes.
            Fails(() => Mapper.Write(Chain(deep), Json.ToText()));
        });
    }

    [Fact]
    public void AJsonTargetGivenALimitOfTenRefusesTheEleventhLevel()
    {
        Writing ten = new(JsonNamingPolicy.CamelCase, maxDepth: 10);
        string item = ChainText(10, "id", "next");

        Link cycle = new() { Id = 1 };
        cycle.Next = cycle;

        foreach (JsonForm form in JsonForms)
        {
            Assert.Equal(item, form.One(ten, Chain(10)));
            Fails(() => form.One(ten, Chain(11)));
            Fails(() => form.One(ten, cycle));

            Assert.Equal($"[{item},{item}]", form.All(ten, [Chain(10), Chain(10)]));
            Fails(() => form.All(ten, [Chain(11)]));

            Assert.Equal($"[{item}]", form.AllOfAStream(ten, [Chain(10)]));
            Fails(() => form.AllOfAStream(ten, [Chain(10), Chain(11)]));

            Assert.Equal($"[{item}]", form.AllAwaited(ten, [Chain(10)]));
            Fails(() => form.AllAwaited(ten, [Chain(10), Chain(11)]));
        }

        Assert.Equal("[[[[[[[[[[7]]]]]]]]]]", Mapper.Write(Lists(10), Json.ToText(ten)));
        Fails(() => Mapper.Write(Lists(11), Json.ToText(ten)));
        Assert.Equal("""{"x":{"x":{"x":{"x":{"x":{"x":{"x":{"x":{"x":{"x":7}}}}}}}}}}""", Mapper.Write(Dictionaries(10), Json.ToText(ten)));
        Fails(() => Mapper.Write(Dictionaries(11), Json.ToText(ten)));
    }

    [Fact]
    public void AJsonTargetGivenALimitOfFiveThousandWritesATreeThatDeep()
    {
        Link tree = Chain(5_000);

        OnAWideStack(() =>
        {
            Writing deep = new(JsonNamingPolicy.CamelCase, maxDepth: 5_000);
            string text = Mapper.Write(tree, Json.ToText(deep));

            Assert.Equal(ChainText(5_000, "id", "next"), text);
            Assert.Equal($"[{text}]", Mapper.WriteAll(new[] { tree }, Json.ToText(deep)));
            Fails(() => Mapper.Write(Chain(5_001), Json.ToText(deep)));
            Fails(() => Mapper.WriteAll(new[] { Chain(5_001) }, Json.ToText(deep)));
        });
    }

    [Fact]
    public void AWriterTheCallerMadeKeepsTheLimitOfItsOwnOptionsWhateverTheTargetWasGiven()
    {
        Writing deep = new(null, maxDepth: 2_000);

        OnAWideStack(() =>
        {
            // A writer with no options of its own allows 1,000 levels, also where the target allows more.
            using MemoryStream stream = new();

            using (Utf8JsonWriter writer = new(stream))
            {
                Assert.Equal(1, Mapper.Write(Chain(Limit), deep.To(writer)));
            }

            Assert.Equal(ChainText(Limit), Encoding.UTF8.GetString(stream.ToArray()));
            Assert.Contains("maximum allowed depth of 1000", RefusedByTheWriter(new JsonWriterOptions(), writer => Mapper.Write(Chain(Limit + 1), deep.To(writer))));

            // Such a writer counts the array around the items of WriteAll: an item 1,000 deep is a level too many for it.
            Assert.Contains(
                "maximum allowed depth of 1000",
                RefusedByTheWriter(new JsonWriterOptions(), writer => Mapper.WriteAll(new List<Link> { Chain(Limit) }, Writing.Default.To(writer))));

            // A writer made with a lower limit refuses at that depth.
            JsonWriterOptions five = new() { MaxDepth = 5 };
            using MemoryStream shallow = new();

            using (Utf8JsonWriter writer = new(shallow, five))
            {
                Assert.Equal(1, Mapper.Write(Chain(5), Writing.Default.To(writer)));
            }

            Assert.Equal(ChainText(5), Encoding.UTF8.GetString(shallow.ToArray()));
            Assert.Contains("maximum allowed depth of 5", RefusedByTheWriter(five, writer => Mapper.Write(Chain(6), Writing.Default.To(writer))));

            // A writer made with a higher limit meets the target's, with the library's message.
            JsonWriterOptions wide = new() { MaxDepth = 3_000 };
            using MemoryStream most = new();

            using (Utf8JsonWriter writer = new(most, wide))
            {
                Assert.Equal(1, Mapper.Write(Chain(2_000), deep.To(writer)));
            }

            Assert.Equal(ChainText(2_000), Encoding.UTF8.GetString(most.ToArray()));

            using Utf8JsonWriter beyond = new(new MemoryStream(), wide);

            Fails(() => Mapper.Write(Chain(2_001), deep.To(beyond)));
            beyond.Reset();
            Fails(() => Mapper.Write(Chain(Limit + 1), Writing.Default.To(beyond)));
        });
    }

    /// <summary>
    /// The message of the failure of <paramref name="write"/> to a writer made with <paramref name="options"/>,
    /// which is the writer's own and not the library's.
    /// </summary>
    private static string RefusedByTheWriter(JsonWriterOptions options, Action<Utf8JsonWriter> write)
    {
        using Utf8JsonWriter writer = new(new MemoryStream(), options);
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => write(writer));

        Assert.NotEqual(TooDeep, error.Message);
        return error.Message;
    }

    [Fact]
    public void TheLevelsInsideAJsonElementAreCountedByTheWriterAloneWhichIsGivenOneMoreThanTheTarget()
    {
        Writing ten = new(null, maxDepth: 10);

        // A JsonElement is one value to the target and no level of its own, so what it holds is counted by the
        // writer only: 1,001 levels for a target of 1,000, counted from the outermost level the writer was given.
        foreach (JsonForm form in JsonForms)
        {
            Assert.Equal(Brackets(Limit + 1), form.One(Writing.Default, Element(Limit + 1)));
            Assert.Contains("maximum allowed depth of 1001", RefusedByItsWriter(() => form.One(Writing.Default, Element(Limit + 2))));

            Assert.Equal(Brackets(11), form.One(ten, Element(11)));
            Assert.Contains("maximum allowed depth of 11", RefusedByItsWriter(() => form.One(ten, Element(12))));
        }

        // The object that holds it is a level of the target and of the writer, the array of WriteAll of the writer alone.
        Assert.Equal($$"""{"Value":{{Brackets(Limit)}}}""", Mapper.Write(new Box { Value = Element(Limit) }, Json.ToText()));
        Assert.Contains("maximum allowed depth of 1001", RefusedByItsWriter(() => Mapper.Write(new Box { Value = Element(Limit + 1) }, Json.ToText())));

        Assert.Equal($"[{Brackets(Limit)}]", Mapper.WriteAll(new[] { Element(Limit) }, Json.ToText()));
        Assert.Contains("maximum allowed depth of 1001", RefusedByItsWriter(() => Mapper.WriteAll(new[] { Element(Limit + 1) }, Json.ToText())));

        static string RefusedByItsWriter(Func<string> write)
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(write);

            Assert.NotEqual(TooDeep, error.Message);
            return error.Message;
        }
    }

    /// <summary>The JSON of arrays inside one another, <paramref name="levels"/> of them, the innermost empty.</summary>
    private static string Brackets(int levels) => new string('[', levels) + new string(']', levels);

    /// <summary><see cref="Brackets"/> as a <see cref="JsonElement"/>.</summary>
    private static JsonElement Element(int levels)
    {
        using JsonDocument document = JsonDocument.Parse(Brackets(levels), new JsonDocumentOptions { MaxDepth = levels });
        return document.RootElement.Clone();
    }

    [Fact]
    public void WhereTheLimitIsMoreThanTheStackHoldsTheStackEndsAWriteWithTheSameMessage()
    {
        Marking unlimited = new(maxDepth: int.MaxValue);
        Writing json = new(null, maxDepth: int.MaxValue);

        Link link = new() { Id = 1 };
        link.Next = link;

        List<object> list = [];
        list.Add(list);

        Dictionary<string, object> dictionary = [];
        dictionary["x"] = dictionary;

        Seventeen wide = new();
        wide.Next = wide;

        // A megabyte of stack, asked for by number. The time a failure takes grows with the square of the levels it
        // passes, so these writes must not run where a thread is given the stack of its operating system's choice.
        OnAThread(1024 * 1024, () =>
        {
            foreach (End end in new[] { Ended(unlimited, link), Ended(unlimited, list), Ended(unlimited, dictionary), Ended(unlimited, wide) })
            {
                Assert.True(end.ByTheStack);
                Assert.True(end.Opened > 0);
            }

            // Every form of write through the JSON target, those that are awaited too. The object fails at once on any
            // thread but this one, so none of them can go on to the end of a stack of another size.
            Tethered tethered = new(Thread.CurrentThread);

            foreach (JsonForm form in JsonForms)
            {
                EndsByTheStack(() => form.One(json, tethered));
                EndsByTheStack(() => form.All(json, [tethered]));
                EndsByTheStack(() => form.AllOfAStream(json, [tethered]));
                EndsByTheStack(() => form.AllAwaited(json, [tethered]));
            }
        });

        static void EndsByTheStack(Func<string> write)
        {
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(write);

            Assert.Equal(TooDeep, error.Message);
            Assert.IsType<InsufficientExecutionStackException>(error.InnerException);
        }
    }

    /// <summary>
    /// An object that holds itself and is read on one thread only: on any other its first value fails, so a write
    /// of it that has left the thread it began on ends at its next level.
    /// </summary>
    private sealed class Tethered(Thread thread)
    {
        public int Id => Thread.CurrentThread == thread ? 1 : throw new InvalidOperationException("The write is on a thread it did not begin on.");

        public Tethered Next => this;
    }
}
