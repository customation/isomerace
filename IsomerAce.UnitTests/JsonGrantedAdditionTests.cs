using IsomerAce.Json;

namespace IsomerAce.UnitTests;

/// <summary>
/// The open conversions of <see cref="Source{TItem}"/> that the library's JSON
/// source is written with, and the bound on the key names a target keeps.
/// </summary>
public sealed class JsonGrantedAdditionTests
{
    public enum Level
    {
        Low = 1,
        High = 2,
    }

    public sealed class Place
    {
        public string? City { get; set; }
    }

    public sealed class Settings
    {
        public Level Level { get; set; }

        public Level? Maybe { get; set; }

        public Level Other { get; set; }
    }

    public sealed class Holder
    {
        public Place? Where { get; set; }

        public List<Level> Levels { get; set; } = [];

        public Level Level { get; set; }
    }

    public sealed class NumberHolder
    {
        public long Number { get; set; }
    }

    public sealed class PlaceHolder
    {
        public Place? Where { get; set; }
    }

    public sealed class LevelHolder
    {
        public Settings? Inner { get; set; }

        public Level Level { get; set; }
    }

    /// <summary>The wanted types an open conversion was asked for, in the order it was asked.</summary>
    private sealed class Log
    {
        public List<Type> Asked { get; } = [];
    }

    /// <summary>
    /// A source of text where each name is a value found in a one-line "name=value" item: Level, Maybe, Other, Where, Levels, Number, Inner.
    /// </summary>
    private class LineSource : Source<string>
    {
        public LineSource(Log log, Func<Type, Delegate?> conversion)
        {
            Convert<string>(wanted =>
            {
                log.Asked.Add(wanted);
                return conversion(wanted);
            });
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => Try<string, string>(Value, names[0], $"Value '{names[0]}'");

        private static bool Value(string line, string name, out string value)
        {
            foreach (string pair in line.Split(';'))
            {
                string[] parts = pair.Split('=');

                if (parts.Length > 1 && string.Equals(parts[0], name, StringComparison.OrdinalIgnoreCase))
                {
                    value = parts[1];
                    return true;
                }
            }

            value = null!;
            return false;
        }
    }

    private static Delegate? Levels(Type wanted)
        => wanted == typeof(Level) ? new Func<string, Level>(static text => Enum.Parse<Level>(text, ignoreCase: true)) : null;

    [Fact]
    public void AnEnumIsReadByNameThroughAnOpenConversion()
    {
        LineSource source = new(new Log(), Levels);

        Settings settings = Mapper<Settings>.Map(source.Item("level=high;maybe=low"))!;

        Assert.Equal(Level.High, settings.Level);
        Assert.Equal(Level.Low, settings.Maybe);
        Assert.Equal((Level)0, settings.Other);
    }

    [Fact]
    public void ANullableMemberIsAskedAsItsValueType()
    {
        Log log = new();

        Mapper<Settings>.Map(new LineSource(log, Levels).Item("maybe=low"));

        // The target itself is asked too, whether the source converts an item to it; a nullable member is asked as its value type only.
        Assert.Equal([typeof(Settings), typeof(Level)], log.Asked.Distinct());
    }

    [Fact]
    public void TheConversionIsAskedOnceForATypeInOneCompilationAndNeverForAnItem()
    {
        Log log = new();
        LineSource source = new(log, Levels);

        Func<string, Settings> map = source.For<Settings>();
        int asked = log.Asked.Count;

        Assert.Equal(2, asked);
        Assert.Equal(1, log.Asked.Count(type => type == typeof(Settings)));
        Assert.Equal(1, log.Asked.Count(type => type == typeof(Level)));

        for (int i = 0; i < 5; i++)
        {
            map("level=low;maybe=high;other=low");
        }

        Mapper<Settings>.Map(source.Item("level=high"));
        Assert.Equal(asked, log.Asked.Count);
    }

    [Fact]
    public void AMemberThatIsAlreadyTheWantedTypeOrConvertsExactlyIsNotAsked()
    {
        Log log = new();
        LineSource source = new(log, Levels);

        Assert.Equal("x", Mapper<string>.Map(source.Item("x")));
        Assert.Empty(log.Asked);
    }

    [Fact]
    public void AnExactConversionWinsOverAnOpenOne()
    {
        Log log = new();

        ExactSource source = new(log);

        Assert.Equal(Level.Low, Mapper<Settings>.Map(source.Item("level=high"))!.Level);
        Assert.DoesNotContain(typeof(Level), log.Asked);
    }

    private sealed class ExactSource : LineSource
    {
        public ExactSource(Log log)
            : base(log, Levels)
        {
            Convert<string, Level>(static _ => Level.Low);
        }
    }

    [Fact]
    public void AnOpenConversionIsUsedBeforeRulesFourAndFive()
    {
        Log log = new();

        // A string item that is an object would be mapped as a nested object (rule 4), and a list through the elements (rule 5).
        LineSource source = new(log, wanted =>
            wanted == typeof(Place) ? new Func<string, Place>(static text => new Place { City = text.ToUpperInvariant() })
            : wanted == typeof(List<Level>) ? new Func<string, List<Level>>(static text => [.. text.Split(',').Select(part => Enum.Parse<Level>(part, false))])
            : wanted == typeof(Level) ? new Func<string, Level>(static text => Enum.Parse<Level>(text, false))
            : null);

        Holder holder = Mapper<Holder>.Map(source.Item("where=oslo;levels=Low,High;level=High"))!;

        Assert.Equal("OSLO", holder.Where!.City);
        Assert.Equal([Level.Low, Level.High], holder.Levels);
        Assert.Equal(Level.High, holder.Level);
    }

    [Fact]
    public void WithoutAnAnswerTheEngineGoesOnAsItDidBefore()
    {
        Log log = new();
        LineSource source = new(log, static _ => null);

        // A number is read from the text by the engine, as a type it has a conversion from text for.
        Assert.Equal(12L, Mapper<NumberHolder>.Map(source.Item("number=12"))!.Number);
        Assert.Contains(typeof(long), log.Asked);

        // A nested object is mapped by the source's own method (rule 4): the item is the line again, with no value of its own.
        Assert.NotNull(Mapper<PlaceHolder>.Map(source.Item("where=city"))!.Where);
    }

    [Fact]
    public void ADelegateOfTheWrongTypeIsAnInvalidOperationThatNamesTheSourceAndTheTypes()
    {
        LineSource source = new(new Log(), static wanted => wanted == typeof(long) ? new Func<string, int>(static _ => 1) : null);

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => source.For<NumberHolder>());

        Assert.Equal(
            "LineSource converts String to Int64 with a Func<String, Int32>, which is not the Func<String, Int64> it must give.",
            failure.Message);
    }

    [Fact]
    public void ADelegateThatIsNotAFuncAtAllIsRefusedTheSameWay()
    {
        LineSource source = new(new Log(), static wanted => wanted == typeof(long) ? new Action<string>(static _ => { }) : null);

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() => source.For<NumberHolder>());

        Assert.Equal(
            "LineSource converts String to Int64 with a Action<String>, which is not the Func<String, Int64> it must give.",
            failure.Message);
    }

    [Fact]
    public void ADelegateOfAnotherSourceTypeIsRefused()
    {
        LineSource source = new(new Log(), static wanted => wanted == typeof(long) ? new Func<object, long>(static _ => 1) : null);

        Assert.Throws<InvalidOperationException>(() => source.For<NumberHolder>());
    }

    [Fact]
    public void WhenManyAreRegisteredTheyAreAskedInOrderAndTheFirstThatAnswersWins()
    {
        List<string> order = [];
        TwoSource source = new(order);

        NumberHolder holder = Mapper<NumberHolder>.Map(source.Item("number=5"))!;

        Assert.Equal(1005L, holder.Number);
        Assert.Equal(["first int64", "second int64"], order.Where(entry => entry.EndsWith("int64", StringComparison.Ordinal)));
    }

    private sealed class TwoSource : LineSource
    {
        public TwoSource(List<string> order)
            : base(new Log(), static _ => null)
        {
            Convert<string>(wanted =>
            {
                order.Add("first " + wanted.Name.ToLowerInvariant());
                return wanted == typeof(Level) ? new Func<string, Level>(static _ => Level.Low) : null;
            });

            Convert<string>(wanted =>
            {
                order.Add("second " + wanted.Name.ToLowerInvariant());
                return wanted == typeof(long) ? new Func<string, long>(static text => long.Parse(text) + 1000) : null;
            });

            Convert<string>(wanted =>
            {
                order.Add("third " + wanted.Name.ToLowerInvariant());
                return wanted == typeof(long) ? new Func<string, long>(static _ => -1) : null;
            });
        }
    }

    [Fact]
    public void AnOpenConversionIsAskedOnlyForTheTypeOfValueItWasRegisteredFor()
    {
        Log log = new();
        IntSource source = new(log);

        Assert.Equal(7, Mapper<Counter>.Map(source.Item("count=7"))!.Count);
        Assert.Empty(log.Asked);
    }

    public sealed class Counter
    {
        public int Count { get; set; }
    }

    private sealed class IntSource : Source<string>
    {
        public IntSource(Log log)
        {
            Convert<string, int>(static text => int.Parse(text));
            Convert<int>(wanted =>
            {
                log.Asked.Add(wanted);
                return null;
            });
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => Try<string>(static (string line, out string value) =>
            {
                value = line[(line.IndexOf('=') + 1)..];
                return true;
            }, "text");
    }

    [Fact]
    public void ANullConversionIsAnArgumentNullException()
    {
        Assert.Equal("conversion", Assert.Throws<ArgumentNullException>(() => new NullSource()).ParamName);
    }

    private sealed class NullSource : Source<string>
    {
        public NullSource()
        {
            Convert<string>(null!);
        }

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => null;
    }

    /// <summary>A source that is registered for an item type of its own, so that no other test is affected.</summary>
    public sealed class Note(string text)
    {
        public string Text => text;
    }

    private sealed class NoteSource : Source<Note>
    {
        public NoteSource()
        {
            Convert<string>(static wanted => wanted == typeof(Level) ? new Func<string, Level>(static text => Enum.Parse<Level>(text, true)) : null);
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<Note>? Find(IReadOnlyList<string> names)
            => Of(static note => note.Text, "Text");
    }

    public sealed class NoteSummary
    {
        [SourceName("Text")]
        public string? Words { get; set; }
    }

    [Fact]
    public void ARegisteredSourceUsesItsOpenConversionsToo()
    {
        Mapper.AddSource(new NoteSource());

        Settings settings = Mapper<Settings>.Map(new Note("high"))!;

        // The note has a value for every name, and each member of the enum is read from it by name.
        Assert.Equal(Level.High, settings.Level);
        Assert.Equal(Level.High, settings.Maybe);
        Assert.Equal("high", Mapper<NoteSummary>.Map(new Note("high"))!.Words);
        Assert.Equal(Level.High, Mapper<LevelOfText>.Map(new NoteSource().Item(new Note("high")))!.Text);
    }

    public sealed class LevelOfText
    {
        public Level Text { get; set; }
    }

    [Fact]
    public void ARegisteredSourceMapsAnEnumByNameThroughMapper()
    {
        Mapper.AddSource(new NoteSource());

        Assert.Equal(Level.Low, Mapper<LevelOfText>.Map(new Note("low"))!.Text);
        Assert.Equal([Level.Low, Level.High], Mapper<LevelOfText>.MapAll(new List<Note> { new("low"), new("high") }).Select(item => item.Text));
    }

    [Fact]
    public void TwoFindsOfOneValueStayEqualWhenTheConversionIsGivenAFreshDelegateEachTime()
    {
        // The same enum used in an object, in a nested object and in a list: the engine finds the value more than once.
        LineSource source = new(new Log(), static wanted => wanted == typeof(Level)
            ? Delegate.CreateDelegate(typeof(Func<string, Level>), typeof(JsonGrantedAdditionTests).GetMethod(nameof(Parse), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!)
            : null);

        LevelHolder holder = Mapper<LevelHolder>.Map(source.Item("level=high;inner=x"))!;

        Assert.Equal(Level.High, holder.Level);
        Assert.NotNull(holder.Inner);
        Assert.Equal(Level.Low, Mapper<Settings>.Map(source.Item("level=low"))!.Level);
    }

    private static Level Parse(string text) => Enum.Parse<Level>(text, ignoreCase: true);

    /// <summary>A target that counts how often it names a key, which it does once for each key it keeps.</summary>
    private sealed class CountingTarget : Target<List<string>, string>
    {
        public CountingTarget(Action count)
            : base(name =>
            {
                count();
                return name;
            })
        {
            Put<int>(static (writer, name, value) => writer.Add(name + "=" + value));
            Item(static _ => { }, static _ => { });
        }
    }

    private static Dictionary<string, int> Keys(int count) => Enumerable.Range(0, count).ToDictionary(number => "key" + number, number => number);

    [Fact]
    public void ADictionaryWithManyKeysIsWrittenRightAndKeepsAtMostAThousandAndTwentyFourNames()
    {
        int calls = 0;
        CountingTarget target = new(() => calls++);
        Dictionary<string, int> keys = Keys(5000);

        List<string> first = [];
        Mapper.Write(keys, target.To(first));
        int afterFirst = calls;

        List<string> second = [];
        Mapper.Write(keys, target.To(second));

        Assert.Equal(Enumerable.Range(0, 5000).Select(number => $"key{number}={number}"), first);
        Assert.Equal(first, second);
        Assert.Equal(5000, afterFirst);

        // Only the first 1,024 distinct keys are kept: each of the others is named again for each write.
        Assert.Equal(5000 - 1024, calls - afterFirst);
    }

    [Fact]
    public void ADictionaryWithFewKeysNamesEachKeyOnce()
    {
        int calls = 0;
        CountingTarget target = new(() => calls++);
        Dictionary<string, int> keys = Keys(100);

        for (int i = 0; i < 3; i++)
        {
            Mapper.Write(keys, target.To([]));
        }

        Assert.Equal(100, calls);
    }

    [Fact]
    public void TheNamesKeptAreThoseOfTheFirstKeysAndAKeyThatIsNotKeptIsStillNamedRight()
    {
        CountingTarget target = new(() => { });
        List<string> writer = [];

        Mapper.Write(Keys(1024), target.To(writer));
        Mapper.Write(new Dictionary<string, int> { ["late"] = 1, ["key3"] = 2 }, target.To(writer));

        Assert.Equal(["late=1", "key3=2"], writer.Skip(1024));
    }

    [Fact]
    public async Task ManyThreadsWritingManyKeysGetTheRightNames()
    {
        CountingTarget target = new(() => { });
        Dictionary<string, int> keys = Keys(3000);
        string expected = string.Join(",", keys.Select(pair => $"{pair.Key}={pair.Value}"));

        string[] results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            List<string> writer = [];
            Mapper.Write(keys, target.To(writer));
            return string.Join(",", writer);
        })));

        Assert.All(results, result => Assert.Equal(expected, result));
    }
}
