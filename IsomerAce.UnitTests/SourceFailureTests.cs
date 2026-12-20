using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// What a source's method says when a value cannot be read or converted, and
/// when a target cannot be built from the source at all: the second is known
/// when the method is made, not when the first item is mapped.
/// </summary>
public sealed class SourceFailureTests
{
    private sealed class Gadget
    {
        public int Size { get; set; }

        public DateTime When { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Dated
    {
        public DateTime When { get; set; }
    }

    private sealed class Counted
    {
        public int Size { get; set; }
    }

    private sealed class Bundle
    {
        public int[] Numbers { get; set; } = [];
    }

    private sealed class Parcel
    {
        public IDisposable? Content { get; set; }
    }

    private sealed class Crate
    {
        public List<IDisposable> Items { get; set; } = [];
    }

    private sealed class Stubborn
    {
        public Stubborn(int size)
        {
            throw new InvalidOperationException("constructor says no");
        }
    }

    private static int Broken(string line) => throw new FormatException("not a number");

    /// <summary>The item is every value; the size cannot be read.</summary>
    private class BrokenSource : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => names[0] == "Size" ? Of<int>(Broken, "Value 'Size'") : Of(static line => line, "Value 'any'");
    }

    private sealed class LoudSource : BrokenSource
    {
        protected override Exception Failed(Exception error, string what) => new ArgumentException($"line 7: {what}", error);
    }

    private sealed class ConvertingSource : Source<string>
    {
        public ConvertingSource()
        {
            Convert<string, DateTime>(static text => throw new FormatException("bad date"));
        }

        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line, $"Value '{names[0]}'");
    }

    private sealed class UnlessSource : Source<string>
    {
        protected override SourceValue<string>? Find(IReadOnlyList<string> names)
            => Of(static line => line, "Value 'size'").Unless(static line => throw new FormatException("cannot tell"));
    }

    /// <summary>The line is a list of parts, separated by commas.</summary>
    private sealed class PartsSource : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line.Split(','), "The parts");
    }

    private sealed class EchoSource : Source<string>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => Of(static line => line, "The line");
    }

    [Fact]
    public void AValueThatFailsIsReportedWithItsDescriptionAndTheMemberItWasFor()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Gadget>.Map(new BrokenSource().Item("5")));

        Assert.Equal("Value 'Size' could not be read into Gadget.Size (Int32): not a number", error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void ASourceSaysWhatToThrow()
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => Mapper<Gadget>.Map(new LoudSource().Item("5")));

        Assert.Equal("line 7: Value 'Size' could not be read into Gadget.Size (Int32)", error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void AFailureWhileFillingAnExistingObjectIsReportedTheSameWay()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Gadget>.Map(new BrokenSource().Item("5"), new Gadget()));

        Assert.Equal("Value 'Size' could not be read into Gadget.Size (Int32): not a number", error.Message);
    }

    [Fact]
    public void AFailureOfARegisteredConversionIsReported()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Dated>.Map(new ConvertingSource().Item("2020-01-01")));

        Assert.Equal("Value 'When' could not be read into Dated.When (DateTime): bad date", error.Message);
    }

    [Fact]
    public void AFailureOfTheEnginesOwnConversionIsReported()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Counted>.Map(new EchoSource().Item("many")));

        Assert.StartsWith("The line could not be read into Counted.Size (Int32): ", error.Message);
        Assert.EndsWith(error.InnerException!.Message, error.Message);
    }

    [Fact]
    public void AFailureOfACheckThatSaysAValueIsMissingIsReported()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Counted>.Map(new UnlessSource().Item("5")));

        Assert.Equal("Value 'size' could not be read into Counted.Size (Int32): cannot tell", error.Message);
    }

    [Fact]
    public void AConstructorThatThrowsIsReportedAsSuch()
    {
        DataException error = Assert.Throws<DataException>(() => Mapper<Stubborn>.Map(new EchoSource().Item("5")));

        Assert.Equal("The object could not be constructed: constructor says no", error.Message);
    }

    [Fact]
    public void ATargetWithNoConversionIsAnErrorWhenTheMethodIsMadeNotWhenAnItemIsMapped()
    {
        EchoSource source = new();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => source.For<Bundle>());

        Assert.Equal(
            "Bundle cannot be built from the values of String: Bundle.Numbers (Int32[]) has no usable source. There is no mapping from String to Int32[].",
            error.Message);

        // Nothing was kept of the failed attempt.
        Assert.Equal(error.Message, Assert.Throws<InvalidOperationException>(() => Mapper<Bundle>.Map(source.Item("1"))).Message);
    }

    [Fact]
    public void ATargetThatCannotBeBuiltInsideAnotherIsAnErrorWhenTheOuterMethodIsMade()
    {
        EchoSource source = new();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => source.For<Parcel>());

        Assert.Equal("System.IDisposable cannot be built: it is abstract.", error.Message);
    }

    [Fact]
    public void ATargetThatCannotBeBuiltAsAnElementIsAnErrorWhenTheOuterMethodIsMade()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => new PartsSource().For<Crate>());

        Assert.Equal("System.IDisposable cannot be built: it is abstract.", error.Message);
    }

    [Fact]
    public void AMethodThatCouldNotBeMadeDoesNotStopOthersFromBeingMade()
    {
        EchoSource source = new();

        Assert.Throws<InvalidOperationException>(() => source.For<Parcel>());

        Assert.Equal(5, Mapper<Counted>.Map(source.Item("5")).Size);
    }
}
