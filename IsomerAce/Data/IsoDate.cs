namespace IsomerAce.Data;

/// <summary>
/// Reads and writes the common ISO 8601 forms of a date and time straight from
/// and to UTF-8 bytes: <c>yyyy-MM-dd</c>, then optionally <c>T</c> or a space and
/// <c>HH:mm</c>, optionally <c>:ss</c>, optionally a fraction of one to seven
/// digits, optionally <c>Z</c> or an offset <c>±HH:mm</c>. It is what files
/// mostly hold, and reading it takes a fraction of the time the general
/// parsers take. Whatever it does not take is left to those. What it writes has
/// a <c>T</c>, the seconds, and the fraction as far as it is not zero.
/// </summary>
internal static class IsoDate
{
    /// <summary>What followed the time.</summary>
    internal enum Zone : byte
    {
        /// <summary>Nothing.</summary>
        None,

        /// <summary>A <c>Z</c>.</summary>
        Utc,

        /// <summary>An offset.</summary>
        Offset,
    }

    /// <summary>
    /// The date and time in <paramref name="text"/> as ticks on its own
    /// clock, with what followed the time. False when the text is not in one
    /// of the forms above or names a date or time that does not exist.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> text, out long ticks, out Zone zone, out int offsetMinutes)
    {
        ticks = 0;
        zone = Zone.None;
        offsetMinutes = 0;

        if (text.Length < 10 || text[4] != (byte)'-' || text[7] != (byte)'-'
            || !Two(text, 0, out int century) || !Two(text, 2, out int years)
            || !Two(text, 5, out int month) || !Two(text, 8, out int day))
        {
            return false;
        }

        int year = (century * 100) + years;
        if (year == 0 || month is 0 or > 12 || day == 0 || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        int hour = 0;
        int minute = 0;
        int second = 0;
        int fraction = 0;

        if (text.Length > 10)
        {
            if ((text[10] != (byte)'T' && text[10] != (byte)' ') || text.Length < 16 || text[13] != (byte)':'
                || !Two(text, 11, out hour) || !Two(text, 14, out minute) || hour > 23 || minute > 59)
            {
                return false;
            }

            int index = 16;
            if (index < text.Length && text[index] == (byte)':')
            {
                if (text.Length < 19 || !Two(text, 17, out second) || second > 59)
                {
                    return false;
                }

                index = 19;
                if (index < text.Length && text[index] == (byte)'.')
                {
                    // A tick is a ten-millionth of a second: the first digit counts a million of them.
                    int unit = 1_000_000;
                    int first = ++index;
                    for (; index < text.Length && (uint)(text[index] - '0') <= 9; index++)
                    {
                        if (index - first == 7)
                        {
                            return false;
                        }

                        fraction += (text[index] - '0') * unit;
                        unit /= 10;
                    }

                    if (index == first)
                    {
                        return false;
                    }
                }
            }

            if (index < text.Length)
            {
                byte sign = text[index];
                if (sign == (byte)'Z' && index + 1 == text.Length)
                {
                    zone = Zone.Utc;
                }
                else if ((sign == (byte)'+' || sign == (byte)'-') && text.Length == index + 6 && text[index + 3] == (byte)':'
                    && Two(text, index + 1, out int hours) && Two(text, index + 4, out int minutes)
                    && minutes <= 59 && (hours * 60) + minutes <= 14 * 60)
                {
                    zone = Zone.Offset;
                    offsetMinutes = sign == (byte)'-' ? -((hours * 60) + minutes) : (hours * 60) + minutes;
                }
                else
                {
                    return false;
                }
            }
        }

        ticks = new DateTime(year, month, day, hour, minute, second).Ticks + fraction;
        return true;
    }

    /// <summary>Writes the date alone.</summary>
    /// <returns>How many bytes were written.</returns>
    public static int WriteDate(Span<byte> target, int year, int month, int day)
    {
        // The last index first, so that the length is checked once.
        target[9] = Digit(day % 10);
        WriteTwo(target, 0, year / 100);
        WriteTwo(target, 2, year % 100);
        target[4] = (byte)'-';
        WriteTwo(target, 5, month);
        target[7] = (byte)'-';
        target[8] = Digit(day / 10);
        return 10;
    }

    /// <summary>Writes a time of day, given in ticks.</summary>
    /// <returns>How many bytes were written.</returns>
    public static int WriteTime(Span<byte> target, long ticks)
    {
        int seconds = (int)(ticks / TimeSpan.TicksPerSecond);
        int fraction = (int)(ticks % TimeSpan.TicksPerSecond);
        int minutes = seconds / 60;

        WriteTwo(target, 0, minutes / 60);
        target[2] = (byte)':';
        WriteTwo(target, 3, minutes % 60);
        target[5] = (byte)':';
        WriteTwo(target, 6, seconds % 60);

        if (fraction == 0)
        {
            return 8;
        }

        target[8] = (byte)'.';
        int digits = 7;

        for (; fraction % 10 == 0; fraction /= 10)
        {
            digits--;
        }

        for (int i = 8 + digits; i > 8; i--)
        {
            target[i] = Digit(fraction % 10);
            fraction /= 10;
        }

        return 9 + digits;
    }

    /// <summary>Writes a date and time: with a <c>Z</c> where it is UTC, its offset where it is local time, and nothing after it where it is neither.</summary>
    /// <returns>How many bytes were written.</returns>
    public static int Write(Span<byte> target, DateTime value)
    {
        int length = WriteClock(target, value);

        switch (value.Kind)
        {
            case DateTimeKind.Utc:
                target[length] = (byte)'Z';
                return length + 1;

            case DateTimeKind.Local:
                return length + WriteOffset(target[length..], TimeZoneInfo.Local.GetUtcOffset(value));

            default:
                return length;
        }
    }

    /// <summary>Writes a date and time with its offset.</summary>
    /// <returns>How many bytes were written.</returns>
    public static int Write(Span<byte> target, DateTimeOffset value)
    {
        int length = WriteClock(target, value.DateTime);
        return length + WriteOffset(target[length..], value.Offset);
    }

    private static int WriteClock(Span<byte> target, DateTime value)
    {
        int length = WriteDate(target, value.Year, value.Month, value.Day);
        target[length++] = (byte)'T';
        return length + WriteTime(target[length..], value.TimeOfDay.Ticks);
    }

    private static int WriteOffset(Span<byte> target, TimeSpan offset)
    {
        int minutes = (int)(offset.Ticks / TimeSpan.TicksPerMinute);
        target[0] = minutes < 0 ? (byte)'-' : (byte)'+';
        minutes = Math.Abs(minutes);
        WriteTwo(target, 1, minutes / 60);
        target[3] = (byte)':';
        WriteTwo(target, 4, minutes % 60);
        return 6;
    }

    private static void WriteTwo(Span<byte> target, int index, int value)
    {
        target[index + 1] = Digit(value % 10);
        target[index] = Digit(value / 10);
    }

    private static byte Digit(int value) => (byte)('0' + value);

    /// <summary>The two digits at <paramref name="index"/> as a number.</summary>
    private static bool Two(ReadOnlySpan<byte> text, int index, out int value)
    {
        uint tens = (uint)(text[index] - '0');
        uint ones = (uint)(text[index + 1] - '0');
        value = (int)((tens * 10) + ones);
        return tens <= 9 && ones <= 9;
    }
}
