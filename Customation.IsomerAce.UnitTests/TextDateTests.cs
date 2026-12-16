namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// A date read from a string member. A fraction that rounds up past the last
/// tick of 9999-12-31 is a FormatException on every runtime.
/// </summary>
public sealed class TextDateTests
{
    public class DateText
    {
        public string? Moment { get; set; }
    }

    public class DateValue
    {
        public DateTime Moment { get; set; }
    }

    public class OffsetValue
    {
        public DateTimeOffset Moment { get; set; }
    }

    private const string PastTheLastTick = "9999-12-31T23:59:59.99999999";

    [Fact]
    public void ATextPastTheLastTickIsAFormatExceptionForADateTime()
        => Assert.Throws<FormatException>(() => Mapper<DateValue>.Map(new DateText { Moment = PastTheLastTick }));

    [Fact]
    public void ATextPastTheLastTickIsAFormatExceptionForADateTimeOffset()
        => Assert.Throws<FormatException>(() => Mapper<OffsetValue>.Map(new DateText { Moment = PastTheLastTick }));

    [Fact]
    public void ATextThatIsNoDateIsAFormatException()
    {
        Assert.Throws<FormatException>(() => Mapper<DateValue>.Map(new DateText { Moment = "not a date" }));
        Assert.Throws<FormatException>(() => Mapper<OffsetValue>.Map(new DateText { Moment = "not a date" }));
    }
}
