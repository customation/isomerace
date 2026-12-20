using System.Linq.Expressions;

namespace IsomerAce.UnitTests;

/// <summary>
/// A value is read by a delegate the caller gives. The engine calls the method
/// itself where that is safe and the delegate otherwise; every form of delegate
/// must give the same results.
/// </summary>
public sealed class SourceDelegateTests
{
    private sealed class Number
    {
        public int Value { get; set; } = 7;
    }

    private sealed class ReadSource(Func<string, int> read) : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(read, "The number");
    }

    private sealed class ReadWithArgumentSource(Func<string, int, int> read) : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(read, 20, "The number");
    }

    private sealed class TrySource(TryRead<string, int> read) : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Try(read, "The number");
    }

    private sealed class TryWithArgumentSource(TryRead<string, int, int> read) : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Try(read, 20, "The number");
    }

    private sealed class UnlessSource(Func<string, bool> missing) : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => Of(static line => int.Parse(line), "The number").Unless(missing);
    }

    private sealed class ConvertSource : Source<string>
    {
        public ConvertSource(Func<string, int> convert)
        {
            Convert(convert);
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line, "The text");
    }

    private struct StructParser(int offset)
    {
        public int Parse(string line) => int.Parse(line) + offset;
    }

    private interface IParse
    {
        int Parse(string line);
    }

    private sealed class Explicit : IParse
    {
        int IParse.Parse(string line) => int.Parse(line) + 1;
    }

    private static int ParseStatic(string line) => int.Parse(line);

    private static bool TryParseStatic(string line, out int value) => int.TryParse(line, out value);

    private static int Plus(string line, int addend) => int.Parse(line) + addend;

    private static bool TryPlus(string line, int addend, out int value)
    {
        value = int.Parse(line) + addend;
        return true;
    }

    private static int Read(Func<string, int> read, string line) => Mapper<Number>.Map(new ReadSource(read).Item(line)).Value;

    [Fact]
    public void AStaticLambda()
    {
        Assert.Equal(5, Read(static line => int.Parse(line), "5"));
    }

    [Fact]
    public void ALambdaThatCaptures()
    {
        int offset = 10;

        Assert.Equal(15, Read(line => int.Parse(line) + offset, "5"));
    }

    [Fact]
    public void AStaticMethodGroup()
    {
        Assert.Equal(5, Read(ParseStatic, "5"));
    }

    [Fact]
    public void AnInstanceMethodGroup()
    {
        Assert.Equal(105, Read(new OffsetParser(100).Parse, "5"));
    }

    [Fact]
    public void APrivateMethodOfAnObject()
    {
        Assert.Equal(205, Read(new OffsetParser(200).AsHidden(), "5"));
    }

    [Fact]
    public void AVirtualMethodTheTargetsClassOverridesRunsTheOverride()
    {
        OffsetParser parser = new DoublingParser();

        Assert.Equal(10, Read(parser.Version, "5"));
        Assert.Equal(5, Read(new OffsetParser(0).Version, "5"));
    }

    [Fact]
    public void AMulticastDelegateGivesWhatItsLastTargetGives()
    {
        int calls = 0;
        Func<string, int> both = ParseStatic;
        both += line =>
        {
            calls++;
            return 99;
        };

        Assert.Equal(99, Read(both, "5"));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ADelegateMadeByCompilingAnExpression()
    {
        Expression<Func<string, int>> expression = line => int.Parse(line) + 1000;

        Assert.Equal(1005, Read(expression.Compile(), "5"));
    }

    [Fact]
    public void AMethodOfAStruct()
    {
        StructParser parser = new(7);

        Assert.Equal(12, Read(parser.Parse, "5"));
    }

    [Fact]
    public void AnExtensionMethodMadeADelegate()
    {
        OffsetParser parser = new(50);

        Assert.Equal(55, Read(parser.Extended, "5"));
    }

    [Fact]
    public void ADelegateWhoseParametersAreAWiderTypeThanTheMethodsTake()
    {
        Func<object, int> wide = static value => value.ToString()!.Length + 40;
        Func<string, int> narrow = wide.Invoke;
        Func<string, int> contravariant = wide;

        Assert.Equal(41, Read(narrow, "5"));
        Assert.Equal(41, Read(contravariant, "5"));
    }

    [Fact]
    public void AMethodOfAnInterfaceImplementedExplicitly()
    {
        IParse parse = new Explicit();

        Assert.Equal(6, Read(parse.Parse, "5"));
    }

    [Fact]
    public void ADelegateThatReturnsAWiderTypeThanItsTarget()
    {
        Func<string, string> text = static line => line;
        Func<string, object> covariant = text;

        // A Func<string, object> is not a Func<string, int>: the value is read as object and unboxed by the engine.
        Assert.Equal(5, Mapper<Number>.Map(new BoxedSource(covariant).Item("5")).Value);
    }

    private sealed class BoxedSource(Func<string, object> read) : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(read, "The number");
    }

    [Fact]
    public void AReadWithAnArgument()
    {
        Assert.Equal(25, Mapper<Number>.Map(new ReadWithArgumentSource(Plus).Item("5")).Value);
        Assert.Equal(25, Mapper<Number>.Map(new ReadWithArgumentSource(new Func<string, int, int>(static (line, addend) => int.Parse(line) + addend)).Item("5")).Value);
        Assert.Equal(125, Mapper<Number>.Map(new ReadWithArgumentSource(new Func<string, int, int>((line, addend) => int.Parse(line) + addend + 100)).Item("5")).Value);
    }

    [Fact]
    public void ATryReadOfEachForm()
    {
        Assert.Equal(5, Mapper<Number>.Map(new TrySource(TryParseStatic).Item("5")).Value);
        Assert.Equal(105, Mapper<Number>.Map(new TrySource(new OffsetParser(100).TryParse).Item("5")).Value);
        Assert.Equal(15, Mapper<Number>.Map(new TrySource((string line, out int value) =>
        {
            value = int.Parse(line) + 10;
            return true;
        }).Item("5")).Value);
    }

    [Fact]
    public void ATryReadThatFindsNothingLeavesTheMemberAlone()
    {
        Assert.Equal(7, Mapper<Number>.Map(new TrySource(TryParseStatic).Item("five")).Value);
        Assert.Equal(7, Mapper<Number>.Map(new TrySource(new OffsetParser(-100).TryParse).Item("5")).Value);
        Assert.Equal(7, Mapper<Number>.Map(new TrySource((string line, out int value) =>
        {
            value = 1;
            return false;
        }).Item("5")).Value);
    }

    [Fact]
    public void ATryReadWithAnArgument()
    {
        Assert.Equal(25, Mapper<Number>.Map(new TryWithArgumentSource(TryPlus).Item("5")).Value);
    }

    [Fact]
    public void ACheckOfEachForm()
    {
        Assert.Equal(7, Mapper<Number>.Map(new UnlessSource(static line => line.Length > 0).Item("5")).Value);
        Assert.Equal(5, Mapper<Number>.Map(new UnlessSource(static line => line.Length > 1).Item("5")).Value);

        int limit = 3;
        Assert.Equal(7, Mapper<Number>.Map(new UnlessSource(line => int.Parse(line) > limit).Item("5")).Value);
        Assert.Equal(2, Mapper<Number>.Map(new UnlessSource(line => int.Parse(line) > limit).Item("2")).Value);
    }

    [Fact]
    public void AConversionOfEachForm()
    {
        Assert.Equal(5, Mapper<Number>.Map(new ConvertSource(ParseStatic).Item("5")).Value);
        Assert.Equal(105, Mapper<Number>.Map(new ConvertSource(new OffsetParser(100).Parse).Item("5")).Value);
        Assert.Equal(15, Mapper<Number>.Map(new ConvertSource(static line => int.Parse(line) + 10).Item("5")).Value);
        Assert.Equal(1005, Mapper<Number>.Map(new ConvertSource(((Expression<Func<string, int>>)(line => int.Parse(line) + 1000)).Compile()).Item("5")).Value);
    }
}

internal class OffsetParser(int offset)
{
    public int Parse(string line) => int.Parse(line) + offset;

    public bool TryParse(string line, out int value)
    {
        value = int.Parse(line) + offset;
        return value >= 0;
    }

    public virtual int Version(string line) => int.Parse(line);

    private int Hidden(string line) => int.Parse(line) + offset;

    public Func<string, int> AsHidden() => Hidden;
}

internal sealed class DoublingParser() : OffsetParser(0)
{
    public override int Version(string line) => int.Parse(line) * 2;
}

internal static class OffsetParserExtensions
{
    public static int Extended(this OffsetParser parser, string line) => parser.Parse(line);
}
