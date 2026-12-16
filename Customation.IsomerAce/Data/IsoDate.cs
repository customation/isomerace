namespace Customation.IsomerAce.Data;

/// <summary>
/// Reads the common ISO 8601 forms of a date and time straight from UTF-8
/// bytes: <c>yyyy-MM-dd</c>, then optionally <c>T</c> or a space and
/// <c>HH:mm</c>, optionally <c>:ss</c>, optionally a fraction of one to seven
/// digits, optionally <c>Z</c> or an offset <c>±HH:mm</c>. It is what files
/// mostly hold, and reading it takes a fraction of the time the general
/// parsers take. Whatever it does not take is left to those.
/// </summary>
internal static class IsoDate
{
    /// <summary>What followed the time.</summary>
    public enum Zone : byte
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

    /// <summary>The two digits at <paramref name="index"/> as a number.</summary>
    private static bool Two(ReadOnlySpan<byte> text, int index, out int value)
    {
        uint tens = (uint)(text[index] - '0');
        uint ones = (uint)(text[index + 1] - '0');
        value = (int)((tens * 10) + ones);
        return tens <= 9 && ones <= 9;
    }
}
