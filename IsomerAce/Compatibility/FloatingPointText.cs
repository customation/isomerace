#if NETSTANDARD2_0
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace IsomerAce;

/// <summary>
/// A float or double as text the way newer runtimes write it: the shortest
/// digits that read back as the same value, "-0" for negative zero, and
/// exponent form for very large and very small numbers. .NET Framework
/// writes 15 digits (float: 7), which loses the value for most numbers.
/// </summary>
/// <remarks>
/// The digits are found with whole numbers that lie on the stack. .NET Framework does not read every
/// text as the number nearest to it: digits that lie close to the edge of what reads as the value, and
/// all those of a very small number, are put to its own parser, which takes a string: a text is for any
/// program that reads it, not for this library alone.
/// </remarks>
internal static class FloatingPointText
{
    /// <summary>The most characters a number takes: a sign, 17 digits, a point and an exponent, or zeros before the digits.</summary>
    private const int MaxLength = 32;

    /// <summary>What the search for the digits of a type goes by.</summary>
    /// <param name="Fewest">How many digits it starts with, for a number that has all its bits.</param>
    /// <param name="Most">How many digits always read back.</param>
    /// <param name="FixedLimit">Fixed notation is used while the point is at most this many places after the first digit.</param>
    /// <param name="Edge">
    /// How close to the edge the runtime's parser is asked, as a power of two: within a 2^Edge-th of the way from the value to it.
    /// </param>
    /// <param name="Least">Below this the parser is asked about all digits: it is the further off the smaller a number is.</param>
    private readonly record struct Precision(int Fewest, int Most, int FixedLimit, int Edge, double Least);

    // No normal double has a text shorter than 15 digits that reads back, unless its 15 digits end in zeros; for a float it is six.
    private static readonly Precision OfDouble = new(15, 17, 17, 4, 1E-30);
    private static readonly Precision OfSingle = new(6, 9, 9, 16, 1E-30);

    public static string ToText(double value)
    {
        Span<byte> text = stackalloc byte[MaxLength];
        return Text(text[..Write(value, text)]);
    }

    public static string ToText(float value)
    {
        Span<byte> text = stackalloc byte[MaxLength];
        return Text(text[..Write(value, text)]);
    }

    /// <summary>Writes the text of <paramref name="value"/>, which is ASCII; false where there is no room for it.</summary>
    public static bool TryWrite(double value, Span<byte> destination, out int length)
    {
        Span<byte> text = stackalloc byte[MaxLength];
        return TryCopy(text[..Write(value, text)], destination, out length);
    }

    /// <summary>As <see cref="TryWrite(double, Span{byte}, out int)"/>, for a float.</summary>
    public static bool TryWrite(float value, Span<byte> destination, out int length)
    {
        Span<byte> text = stackalloc byte[MaxLength];
        return TryCopy(text[..Write(value, text)], destination, out length);
    }

    private static bool TryCopy(ReadOnlySpan<byte> text, Span<byte> destination, out int length)
    {
        bool fits = text.TryCopyTo(destination);
        length = fits ? text.Length : 0;
        return fits;
    }

    private static string Text(ReadOnlySpan<byte> text) => Encoding.ASCII.GetString(text);

    private static int Write(double value, Span<byte> text)
    {
        if (TrySpecial(value, text, out int length))
        {
            return length;
        }

        long bits = BitConverter.DoubleToInt64Bits(value) & long.MaxValue;
        int biased = (int)(bits >> 52);
        long fraction = bits & 0xFFFFFFFFFFFFFL;
        Number number = new(
            (ulong)(biased == 0 ? fraction : fraction | (1L << 52)), (biased == 0 ? 1 : biased) - 1075, fraction == 0 && biased > 1, biased == 0, value);
        return Write(number, OfDouble, text, static (text, value) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double back) && back == value);
    }

    private static int Write(float value, Span<byte> text)
    {
        if (TrySpecial(value, text, out int length))
        {
            return length;
        }

        Span<float> one = stackalloc float[] { value };
        int bits = MemoryMarshal.Cast<float, int>(one)[0] & int.MaxValue;
        int biased = bits >> 23;
        int fraction = bits & 0x7FFFFF;
        Number number = new(
            (ulong)(biased == 0 ? fraction : fraction | (1 << 23)), (biased == 0 ? 1 : biased) - 150, fraction == 0 && biased > 1, biased == 0, value);
        return Write(number, OfSingle, text, static (text, value) =>
            float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float back) && back == value);
    }

    /// <summary>The text for NaN, an infinity and zero, which have no digits to find.</summary>
    private static bool TrySpecial(double value, Span<byte> text, out int length)
    {
        bool negative = BitConverter.DoubleToInt64Bits(value) < 0;
        ReadOnlySpan<byte> special = double.IsNaN(value) ? "NaN"u8
            : double.IsInfinity(value) ? negative ? "-Infinity"u8 : "Infinity"u8
            : value == 0 ? negative ? "-0"u8 : "0"u8
            : default;

        special.CopyTo(text);
        length = special.Length;
        return length > 0;
    }

    /// <summary>
    /// A finite number that is not zero as a whole number times a power of two, and its sign. The
    /// numbers below it are half as far away when it is a power of two itself.
    /// </summary>
    private readonly struct Number(ulong mantissa, int binary, bool closerBelow, bool isSmall, double value)
    {
        public ulong Mantissa { get; } = mantissa;

        public int Binary { get; } = binary;

        public bool CloserBelow { get; } = closerBelow;

        /// <summary>Whether it has fewer bits than the others of its type, being among the smallest.</summary>
        public bool IsSmall { get; } = isSmall;

        /// <summary>The number itself.</summary>
        public double Value { get; } = value;
    }

    /// <summary>
    /// Writes the number with the fewest digits that read back as it: the nearest ones of that count, or for a
    /// power of two the ones above it where only those read. The runtime's own digits are not exact beyond 15,
    /// so they are found here with whole numbers.
    /// </summary>
    /// <param name="number">The number.</param>
    /// <param name="precision">What the search goes by.</param>
    /// <param name="text">What is written to.</param>
    /// <param name="reads">Whether the runtime's parser reads a text as a value.</param>
    /// <returns>How many characters are written.</returns>
    private static int Write(Number number, Precision precision, Span<byte> text, Func<string, double, bool> reads)
    {
        // The bits of the largest number there is on the way: the mantissa's, four for a digit, and those of the edge.
        int size = ((Math.Abs(number.Binary) + 64 + precision.Edge) / 32) + 1;

        // The number is value / unit, and half the way to the next one is half / unit: four times each, so that all are whole.
        Whole value = new(stackalloc uint[size], number.Mantissa * 4);
        Whole unit = new(stackalloc uint[size], 4);
        Whole half = new(stackalloc uint[size], 2);
        Whole other = new(stackalloc uint[size], 0);

        if (number.Binary > 0)
        {
            value.ShiftLeft(number.Binary);
            half.ShiftLeft(number.Binary);
        }
        else
        {
            unit.ShiftLeft(-number.Binary);
        }

        // Divided by the power of ten of the first digit, the number is from 1 up to 10.
        int exponent = (int)Math.Floor(Math.Log10(Math.Abs(number.Value)));

        if (exponent > 0)
        {
            unit.MultiplyByPowerOfTen(exponent);
        }
        else
        {
            value.MultiplyByPowerOfTen(-exponent);
            half.MultiplyByPowerOfTen(-exponent);
        }

        // The logarithm is rounded, so it can be one off beside a power of ten.
        if (value.CompareTo(unit) < 0)
        {
            exponent--;
            value.Multiply(10);
            half.Multiply(10);
        }

        other.Set(unit);
        other.Multiply(10);

        if (value.CompareTo(other) >= 0)
        {
            exponent++;
            unit.Set(other);
        }

        // A digit is found from the unit's twofold, fourfold and eightfold, in four comparisons.
        Whole two = new(stackalloc uint[size], 0);
        Whole four = new(stackalloc uint[size], 0);
        Whole eight = new(stackalloc uint[size], 0);
        two.Set(unit);
        two.ShiftLeft(1);
        four.Set(two);
        four.ShiftLeft(1);
        eight.Set(four);
        eight.ShiftLeft(1);

        Span<byte> digits = stackalloc byte[precision.Most];

        for (int count = 1; ; count++)
        {
            int digit = value.Take(eight, 8) + value.Take(four, 4) + value.Take(two, 2) + value.Take(unit, 1);
            digits[count - 1] = (byte)digit;

            // What is left of the value is less than one of the last digit, which is what the unit is.
            if (count >= (number.IsSmall ? 1 : precision.Fewest))
            {
                bool up = IsNearerAbove(value, unit, other, digit);
                Fit fit = up ? FitAbove(value, unit, half, other, number, precision) : FitBelow(value, half, other, number, precision);

                if (fit == Fit.No && !up && number.CloserBelow && FitAbove(value, unit, half, other, number, precision) is var above && above != Fit.No)
                {
                    // A power of two has twice the room above it as below. The nearest
                    // digits lie below and do not read; the next ones up do.
                    up = true;
                    fit = above;
                }

                if (count == precision.Most || fit != Fit.No)
                {
                    int length = Layout(number.Value < 0, digits[..count], up, exponent, precision.FixedLimit, text);

                    if (count == precision.Most || fit == Fit.Yes || reads(Text(text[..length]), number.Value))
                    {
                        return length;
                    }
                }
            }

            value.Multiply(10);
            half.Multiply(10);
        }
    }

    /// <summary>Whether digits read as the number.</summary>
    private enum Fit
    {
        No,

        /// <summary>A reader that rounds correctly reads them so; they are close to where it does not.</summary>
        Close,
        Yes,
    }

    /// <summary>Whether what is left of a value after its digits is more than half of the last one. Halfway goes to the even digit, as the runtime does.</summary>
    private static bool IsNearerAbove(Whole left, Whole unit, Whole other, int digit)
    {
        other.Set(left);
        other.ShiftLeft(1);
        int compared = other.CompareTo(unit);
        return compared > 0 || (compared == 0 && digit % 2 == 1);
    }

    /// <summary>Whether the digits as they are, which are below the value, read as it.</summary>
    private static Fit FitBelow(Whole left, Whole half, Whole other, Number number, Precision precision)
    {
        other.Set(left);

        if (number.CloserBelow)
        {
            other.ShiftLeft(1);
        }

        return FitOf(other, half, number, precision);
    }

    /// <summary>Whether the digits with one more in the last place, which are above the value, read as it.</summary>
    private static Fit FitAbove(Whole left, Whole unit, Whole half, Whole other, Number number, Precision precision)
    {
        other.Set(unit);
        other.Subtract(left);
        return FitOf(other, half, number, precision);
    }

    /// <summary>
    /// The way from the value to the digits against half the way to the next number, which is what a reader that
    /// rounds correctly goes by; exactly half goes to the even mantissa.
    /// </summary>
    private static Fit FitOf(Whole way, Whole half, Number number, Precision precision)
    {
        int compared = way.CompareTo(half);

        if (compared >= 0)
        {
            return compared == 0 && number.Mantissa % 2 == 0 ? Fit.Close : Fit.No;
        }

        // What there is between the digits and the edge.
        way.SubtractFrom(half);
        way.ShiftLeft(precision.Edge);
        return Math.Abs(number.Value) >= precision.Least && way.CompareTo(half) >= 0 ? Fit.Yes : Fit.Close;
    }

    /// <summary>Digits and the power of ten of the first one, in fixed or exponent notation; how many characters it is.</summary>
    private static int Layout(bool negative, ReadOnlySpan<byte> values, bool up, int exponent, int fixedLimit, Span<byte> text)
    {
        int count = values.Length;

        // One more in the last place: nines at the end become zeros, which are not written.
        while (up && count > 0 && values[count - 1] == 9)
        {
            count--;
        }

        while (!up && values[count - 1] == 0)
        {
            count--;
        }

        Span<byte> digits = stackalloc byte[values.Length];

        for (int i = 0; i < count; i++)
        {
            digits[i] = (byte)('0' + values[i]);
        }

        if (up && count > 0)
        {
            digits[count - 1]++;
        }
        else if (up)
        {
            // Rounded up to the next power of ten.
            digits[0] = (byte)'1';
            count = 1;
            exponent++;
        }

        digits = digits[..count];

        // The number of digits before the point; zero or less for a fraction.
        int point = exponent + 1;
        int length = 0;

        if (negative)
        {
            text[length++] = (byte)'-';
        }

        if (point > fixedLimit || point < -3)
        {
            text[length++] = digits[0];

            if (count > 1)
            {
                text[length++] = (byte)'.';
                Append(text, digits[1..], ref length);
            }

            int power = Math.Abs(exponent);
            text[length++] = (byte)'E';
            text[length++] = (byte)(exponent < 0 ? '-' : '+');

            if (power >= 100)
            {
                text[length++] = (byte)('0' + (power / 100));
            }

            text[length++] = (byte)('0' + (power / 10 % 10));
            text[length++] = (byte)('0' + (power % 10));
        }
        else if (point <= 0)
        {
            Append(text, "0.000"u8[..(2 - point)], ref length);
            Append(text, digits, ref length);
        }
        else if (point >= count)
        {
            Append(text, digits, ref length);
            text.Slice(length, point - count).Fill((byte)'0');
            length += point - count;
        }
        else
        {
            Append(text, digits[..point], ref length);
            text[length++] = (byte)'.';
            Append(text, digits[point..], ref length);
        }

        return length;
    }

    private static void Append(Span<byte> text, ReadOnlySpan<byte> part, ref int length)
    {
        part.CopyTo(text[length..]);
        length += part.Length;
    }

    /// <summary>A whole number in memory of the caller's, lowest word first. Those that are worked with together have as many words.</summary>
    private readonly ref struct Whole
    {
        private readonly Span<uint> _words;

        public Whole(Span<uint> words, ulong value)
        {
            _words = words;
            _words.Clear();
            _words[0] = (uint)value;
            _words[1] = (uint)(value >> 32);
        }

        public void Set(Whole other) => other._words.CopyTo(_words);

        public int CompareTo(Whole other)
        {
            for (int i = _words.Length - 1; i >= 0; i--)
            {
                if (_words[i] != other._words[i])
                {
                    return _words[i] < other._words[i] ? -1 : 1;
                }
            }

            return 0;
        }

        public void Multiply(uint factor)
        {
            ulong carry = 0;

            foreach (ref uint word in _words)
            {
                carry += (ulong)word * factor;
                word = (uint)carry;
                carry >>= 32;
            }
        }

        public void MultiplyByPowerOfTen(int power)
        {
            for (; power >= 9; power -= 9)
            {
                Multiply(1_000_000_000);
            }

            for (; power > 0; power--)
            {
                Multiply(10);
            }
        }

        public void ShiftLeft(int bits)
        {
            int whole = bits / 32;

            if (whole > 0)
            {
                _words[..^whole].CopyTo(_words[whole..]);
                _words[..whole].Clear();
            }

            Multiply(1u << (bits % 32));
        }

        /// <summary>Takes a number from this one if it is not larger; what it stands for if so, and 0 if not.</summary>
        public int Take(Whole other, int times)
        {
            if (CompareTo(other) < 0)
            {
                return 0;
            }

            Subtract(other);
            return times;
        }

        /// <summary>Takes a number that is not larger from this one.</summary>
        public void Subtract(Whole other)
        {
            long borrow = 0;

            for (int i = 0; i < _words.Length; i++)
            {
                borrow += (long)_words[i] - other._words[i];
                _words[i] = (uint)borrow;
                borrow >>= 32;
            }
        }

        /// <summary>Becomes what is left of a number that is not smaller when this is taken from it.</summary>
        public void SubtractFrom(Whole other)
        {
            long borrow = 0;

            for (int i = 0; i < _words.Length; i++)
            {
                borrow += (long)other._words[i] - _words[i];
                _words[i] = (uint)borrow;
                borrow >>= 32;
            }
        }
    }
}
#endif
