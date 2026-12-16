#if NETSTANDARD2_0
using System.Globalization;
using System.Numerics;
using System.Text;

namespace Customation.IsomerAce;

/// <summary>
/// A float or double as text the way newer runtimes write it: the shortest
/// digits that read back as the same value, "-0" for negative zero, and
/// exponent form for very large and very small numbers. .NET Framework
/// writes 15 digits (float: 7), which loses the value for most numbers.
/// </summary>
internal static class FloatingPointText
{
    // Fixed notation is used while the point is at most this many places after the first digit.
    private const int DoubleFixedLimit = 17;
    private const int SingleFixedLimit = 9;

    public static string ToText(double value)
    {
        if (SpecialText(value, out string? special, out bool negative))
        {
            return special!;
        }

        double magnitude = Math.Abs(value);
        long bits = BitConverter.DoubleToInt64Bits(magnitude);
        int biased = (int)(bits >> 52);
        long fraction = bits & 0xFFFFFFFFFFFFFL;
        Number number = new(biased == 0 ? fraction : fraction | (1L << 52), (biased == 0 ? 1 : biased) - 1075, fraction == 0 && biased > 1);

        // No normal double has a text shorter than 15 digits that reads back, unless its 15 digits end in zeros.
        for (int digits = biased == 0 ? 1 : 15; ; digits++)
        {
            string cut = Cut(number, magnitude, digits, out int exponent, out bool exact);
            string text = Layout(negative, cut, exponent, DoubleFixedLimit);
            if (digits == 17 || (exact && FloatingPointParsing.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double back)
                && BitConverter.DoubleToInt64Bits(Math.Abs(back)) == bits))
            {
                return text;
            }
        }
    }

    public static string ToText(float value)
    {
        if (SpecialText(value, out string? special, out bool negative))
        {
            return special!;
        }

        float magnitude = Math.Abs(value);
        int bits = BitConverter.ToInt32(BitConverter.GetBytes(magnitude), 0);
        int biased = bits >> 23;
        int fraction = bits & 0x7FFFFF;
        Number number = new(biased == 0 ? fraction : fraction | (1 << 23), (biased == 0 ? 1 : biased) - 150, fraction == 0 && biased > 1);

        // Six digits always read back as some float, so the search for this one starts there.
        for (int digits = biased == 0 ? 1 : 6; ; digits++)
        {
            string cut = Cut(number, magnitude, digits, out int exponent, out bool exact);
            string text = Layout(negative, cut, exponent, SingleFixedLimit);
            if (digits == 9 || (exact && FloatingPointParsing.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float back)
                && BitConverter.ToInt32(BitConverter.GetBytes(Math.Abs(back)), 0) == bits))
            {
                return text;
            }
        }
    }

    /// <summary>The text for NaN, an infinity and zero, which have no digits to find.</summary>
    private static bool SpecialText(double value, out string? text, out bool negative)
    {
        NumberFormatInfo symbols = NumberFormatInfo.InvariantInfo;
        negative = BitConverter.DoubleToInt64Bits(value) < 0;
        text = null;

        if (double.IsNaN(value))
        {
            text = symbols.NaNSymbol;
        }
        else if (double.IsInfinity(value))
        {
            text = negative ? symbols.NegativeInfinitySymbol : symbols.PositiveInfinitySymbol;
        }
        else if (value == 0)
        {
            text = negative ? "-0" : "0";
        }

        return text != null;
    }

    /// <summary>
    /// A positive finite number as a whole number times a power of two. The
    /// numbers below it are half as far away when it is a power of two itself.
    /// </summary>
    private readonly struct Number(BigInteger mantissa, int binary, bool closerBelow)
    {
        public BigInteger Mantissa { get; } = mantissa;

        public int Binary { get; } = binary;

        public bool CloserBelow { get; } = closerBelow;
    }

    /// <summary>
    /// The number of <paramref name="count"/> digits that stands for a positive
    /// value, as its digits and the power of ten of the first one, and whether
    /// a reader that rounds correctly takes those digits for the value. It is
    /// the nearest one, or for a power of two the one above it where only that
    /// one reads. The
    /// runtime's own digits are not exact beyond 15, so they are found here with
    /// whole numbers.
    /// </summary>
    private static string Cut(Number number, double approximate, int count, out int exponent, out bool exact)
    {
        exponent = (int)Math.Floor(Math.Log10(approximate));
        BigInteger low = BigInteger.Pow(10, count - 1);
        BigInteger high = low * 10;

        while (true)
        {
            // The value divided by 10^shift, as a fraction.
            int shift = exponent - count + 1;
            BigInteger numerator = number.Mantissa;
            BigInteger denominator = BigInteger.One;
            if (number.Binary > 0)
            {
                numerator <<= number.Binary;
            }
            else
            {
                denominator <<= -number.Binary;
            }

            if (shift > 0)
            {
                denominator *= BigInteger.Pow(10, shift);
            }
            else
            {
                numerator *= BigInteger.Pow(10, -shift);
            }

            BigInteger cut = BigInteger.DivRem(numerator, denominator, out BigInteger rest);

            // Halfway goes to the even digit, as the runtime does.
            BigInteger twice = 2 * rest;
            if (twice > denominator || (twice == denominator && !cut.IsEven))
            {
                cut += 1;
            }

            if (cut < low)
            {
                exponent--;
                continue;
            }

            if (cut > high)
            {
                exponent++;
                continue;
            }

            if (cut == high)
            {
                // Rounded up to the next power of ten: the same number, with one digit less and a higher power.
                cut = low;
                exponent++;
                shift++;
                denominator *= 10;
            }

            exact = Reads(number, numerator, denominator, cut, shift);

            if (!exact && number.CloserBelow && cut * denominator < numerator)
            {
                // A power of two has twice the room above it as below. The nearest
                // digits lie below and do not read; the next ones up may.
                BigInteger above = cut + 1;
                BigInteger aboveDenominator = denominator;
                int aboveShift = shift;
                int aboveExponent = exponent;

                if (above == high)
                {
                    above = low;
                    aboveExponent++;
                    aboveShift++;
                    aboveDenominator *= 10;
                }

                if (Reads(number, numerator, aboveDenominator, above, aboveShift))
                {
                    exponent = aboveExponent;
                    exact = true;
                    return above.ToString(CultureInfo.InvariantCulture);
                }
            }

            return cut.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// Whether <c>cut * 10^shift</c> is nearer to the number than to the numbers
    /// on either side of it, which is what a reader that rounds correctly needs.
    /// The value is <c>numerator / denominator</c> in units of 10^shift.
    /// </summary>
    private static bool Reads(Number number, BigInteger numerator, BigInteger denominator, BigInteger cut, int shift)
    {
        // Half the gap to the next number, in units of 10^shift: 2^(binary - 1) / 10^shift, as a fraction.
        BigInteger halfNumerator = BigInteger.One;
        BigInteger halfDenominator = BigInteger.One;
        if (number.Binary > 1)
        {
            halfNumerator <<= number.Binary - 1;
        }
        else
        {
            halfDenominator <<= 1 - number.Binary;
        }

        if (shift > 0)
        {
            halfDenominator *= BigInteger.Pow(10, shift);
        }
        else
        {
            halfNumerator *= BigInteger.Pow(10, -shift);
        }

        BigInteger difference = cut * denominator - numerator;
        if (difference.Sign < 0 && number.CloserBelow)
        {
            halfDenominator <<= 1;
        }

        // |difference / denominator| against half the gap; exactly half goes to the even mantissa.
        BigInteger left = BigInteger.Abs(difference) * halfDenominator;
        BigInteger right = halfNumerator * denominator;
        return left < right || (left == right && number.Mantissa.IsEven);
    }

    /// <summary>Digits and the power of ten of the first one, in fixed or exponent notation.</summary>
    private static string Layout(bool negative, string cut, int exponent, int fixedLimit)
    {
        string digits = cut.TrimEnd('0');

        // The number of digits before the point; zero or less for a fraction.
        int point = exponent + 1;
        StringBuilder text = new();
        if (negative)
        {
            text.Append('-');
        }

        if (point > fixedLimit || point < -3)
        {
            text.Append(digits[0]);
            if (digits.Length > 1)
            {
                text.Append('.').Append(digits, 1, digits.Length - 1);
            }

            text.Append('E').Append(exponent < 0 ? '-' : '+');
            text.Append(Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture));
        }
        else if (point <= 0)
        {
            text.Append("0.").Append('0', -point).Append(digits);
        }
        else if (point >= digits.Length)
        {
            text.Append(digits).Append('0', point - digits.Length);
        }
        else
        {
            text.Append(digits, 0, point).Append('.').Append(digits, point, digits.Length - point);
        }

        return text.ToString();
    }
}
#endif
