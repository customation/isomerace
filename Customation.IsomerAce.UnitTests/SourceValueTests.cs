namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A value of a source is equal to another that is read the same way: the
/// engine must know that two finds of a name are one value.
/// </summary>
public sealed class SourceValueTests
{
    private readonly record struct Slot(int Start, int Width);

    private sealed class Probe : Source<string>
    {
        protected override SourceValue<string>? Find(IReadOnlyList<string> names) => null;

        public static SourceValue<string> Fixed(Slot slot, string description = "slot")
            => Of<Slot, string>(static (line, at) => line.Substring(at.Start, at.Width), slot, description);

        public static SourceValue<string> Other(Slot slot)
            => Of<Slot, string>(static (line, at) => line.Substring(at.Start, at.Width).Trim(), slot, "slot");

        public static SourceValue<string> Plain(string description = "plain") => Of(static line => line, description);

        public static SourceValue<string> Tried(int key, string description = "tried")
            => Try<int, string>(Read, key, description);

        public static SourceValue<string> Captured(Func<string, string> read) => Of(read, "captured");

        public static SourceValue<string> OfItem(Func<string, string> read, string description) => Of(read, description);

        private static bool Read(string line, int key, out string value)
        {
            value = line;
            return key >= 0;
        }
    }

    private static bool Blank(string line) => line.Length == 0;

    private static bool Shorter(string line, int length) => line.Length < length;

    private static int Radix(string line, int radix) => Convert.ToInt32(line, radix);

    private static bool NoDigits(string line) => !line.Any(char.IsDigit);

    private static int ToInt(string line) => int.Parse(line);

    private static long ToLong(string line) => long.Parse(line);

    [Fact]
    public void TheSameFunctionAndAnEqualArgumentAreEqual()
    {
        SourceValue<string> first = Probe.Fixed(new Slot(2, 3));
        SourceValue<string> second = Probe.Fixed(new Slot(2, 3));

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.True(first.Equals((object)second));
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
    }

    [Fact]
    public void ADifferentArgumentIsNotEqual()
    {
        Assert.NotEqual(Probe.Fixed(new Slot(2, 3)), Probe.Fixed(new Slot(2, 4)));
    }

    [Fact]
    public void ADifferentFunctionIsNotEqual()
    {
        Assert.NotEqual(Probe.Fixed(new Slot(2, 3)), Probe.Other(new Slot(2, 3)));
    }

    [Fact]
    public void TheDescriptionDoesNotTakePart()
    {
        Assert.Equal(Probe.Fixed(new Slot(2, 3), "one"), Probe.Fixed(new Slot(2, 3), "another"));
        Assert.Equal("one", Probe.Fixed(new Slot(2, 3), "one").Description);
    }

    [Fact]
    public void ACheckMakesAValueUnequalToWhatHasNone()
    {
        SourceValue<string> plain = Probe.Plain();

        Assert.NotEqual(plain, plain.Unless(Blank));
    }

    [Fact]
    public void TheSameChecksInTheSameOrderAreEqual()
    {
        SourceValue<string> first = Probe.Plain().Unless(Blank).Unless(NoDigits);
        SourceValue<string> second = Probe.Plain().Unless(Blank).Unless(NoDigits);

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, Probe.Plain().Unless(NoDigits).Unless(Blank));
        Assert.NotEqual(first, Probe.Plain().Unless(Blank));
    }

    [Fact]
    public void ACheckWithAnArgumentIsComparedByItsArgumentToo()
    {
        SourceValue<string> first = Probe.Plain().Unless(Shorter, 3);

        Assert.Equal(first, Probe.Plain().Unless(Shorter, 3));
        Assert.NotEqual(first, Probe.Plain().Unless(Shorter, 4));
    }

    [Fact]
    public void AnAlternativeMakesAValueUnequalToWhatHasNone()
    {
        SourceValue<string> plain = Probe.Plain();

        Assert.NotEqual(plain, plain.Or(ToInt));
        Assert.Equal(plain.Or(ToInt), Probe.Plain().Or(ToInt));
        Assert.NotEqual(plain.Or(ToInt), plain.Or(ToLong));
        Assert.NotEqual(plain.Or(ToInt).Or(ToLong), plain.Or(ToLong).Or(ToInt));
    }

    [Fact]
    public void AnAlternativeWithAnArgumentIsComparedByItsArgumentToo()
    {
        SourceValue<string> plain = Probe.Plain();

        Assert.Equal(plain.Or(Radix, 16), Probe.Plain().Or(Radix, 16));
        Assert.NotEqual(plain.Or(Radix, 16), plain.Or(Radix, 8));
    }

    [Fact]
    public void TheOrderOfReadingTakesPart()
    {
        SourceValue<string> plain = Probe.Plain();

        Assert.NotEqual(plain, plain.At(1));
        Assert.Equal(plain.At(1), Probe.Plain().At(1));
        Assert.NotEqual(plain.At(1), plain.At(2));
    }

    [Fact]
    public void AValueThatMayBeMissingIsNotEqualToOneThatIsAlwaysThere()
    {
        Assert.NotEqual(Probe.Tried(1), Probe.Plain());
        Assert.Equal(Probe.Tried(1), Probe.Tried(1, "another"));
        Assert.NotEqual(Probe.Tried(1), Probe.Tried(2));
    }

    [Fact]
    public void ALambdaThatCapturesIsEqualOnlyToItself()
    {
        static Func<string, string> Capturing(int n) => line => line + n;

        Func<string, string> read = Capturing(1);

        Assert.Equal(Probe.Captured(read), Probe.Captured(read));
        Assert.NotEqual(Probe.Captured(read), Probe.Captured(Capturing(1)));
    }

    [Fact]
    public void ADerivedValueDoesNotChangeTheOneItCameFrom()
    {
        SourceValue<string> plain = Probe.Plain();

        _ = plain.Unless(Blank).Or(ToInt).At(3);

        Assert.Equal(Probe.Plain(), plain);
    }

    [Fact]
    public void ADescriptionAndATypeAreWhatTheValueWasMadeWith()
    {
        SourceValue<string> value = Probe.Fixed(new Slot(0, 1), "Field 'Id'");

        Assert.Equal("Field 'Id'", value.Description);
        Assert.Equal(typeof(string), value.Type);
        Assert.Equal(typeof(string), Probe.Tried(1).Type);
        Assert.Equal(typeof(string), value.Unless(Blank).Or(ToInt).Type);
    }

    [Fact]
    public void ANullValueIsNeverEqual()
    {
        Assert.False(Probe.Plain().Equals(null));
        Assert.False(Probe.Plain().Equals((object?)null));
        Assert.False(Probe.Plain().Equals("plain"));
    }

    [Fact]
    public void ArgumentsAreChecked()
    {
        SourceValue<string> plain = Probe.Plain();

        Assert.Throws<ArgumentNullException>(() => plain.Unless(null!));
        Assert.Throws<ArgumentNullException>(() => plain.Unless<int>(null!, 1));
        Assert.Throws<ArgumentNullException>(() => plain.Or<int>(null!));
        Assert.Throws<ArgumentNullException>(() => plain.Or<int, int>(null!, 1));
        Assert.Throws<ArgumentNullException>(() => Probe.OfItem(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => Probe.OfItem(static line => line, null!));
    }
}
