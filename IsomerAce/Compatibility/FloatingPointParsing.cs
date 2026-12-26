#if NETSTANDARD2_0
using System.Globalization;
using System.Numerics;

namespace IsomerAce;

/// <summary>
/// Floating-point text as newer runtimes read it, in the invariant culture: as the number nearest to the
/// digits, of two that are as near the one whose last bit is zero. .NET Framework can be one step off, reports a
/// number too large for the type as a failure, where newer runtimes give infinity, and reads "-0" as a positive
/// zero where they keep the sign. It also reads NaN and Infinity only in their exact spelling.
/// </summary>
/// <remarks>
/// What is digits with a sign, a point and an exponent is read here. Whether anything else is a number (thousands
/// separators) is for the runtime's parser to say; its digits are read here all the same.
/// </remarks>
internal static class FloatingPointParsing
{
    /// <summary>The number styles that all have to be allowed for a text to be read without asking the runtime.</summary>
    private const NumberStyles Plain = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;

    /// <summary>The longest text that is copied to the stack.</summary>
    private const int StackLength = 64;

    /// <summary>The number in ASCII text; false when it is none.</summary>
    public static bool TryParse(ReadOnlySpan<byte> text, NumberStyles style, out double result)
    {
        ReadOnlySpan<byte> number = Trimmed(text, style);

        if ((style & Plain) == Plain && Digits.TryRead(number, out Digits digits))
        {
            result = ToDouble(digits, number);
            return true;
        }

        return TryOther(FromAscii(text), style, out result);
    }

    /// <summary>As <see cref="TryParse(ReadOnlySpan{byte}, NumberStyles, out double)"/>, for a float.</summary>
    public static bool TryParse(ReadOnlySpan<byte> text, NumberStyles style, out float result)
    {
        ReadOnlySpan<byte> number = Trimmed(text, style);

        if ((style & Plain) == Plain && Digits.TryRead(number, out Digits digits))
        {
            result = ToSingle(digits, number);
            return true;
        }

        return TryOther(FromAscii(text), style, out result);
    }

    /// <summary>The value of the text, or the exception the runtime's parser throws for it.</summary>
    public static double Parse(string text, NumberStyles style)
    {
        Span<byte> ascii = text.Length <= StackLength ? stackalloc byte[text.Length] : new byte[text.Length];
        bool isRead = TryAscii(text, ascii) ? TryParse(ascii, style, out double result) : TryOther(text, style, out result);

        return isRead ? result : double.Parse(text, style, CultureInfo.InvariantCulture);
    }

    /// <summary>The value of the text, or the exception the runtime's parser throws for it.</summary>
    public static float ParseSingle(string text, NumberStyles style)
    {
        Span<byte> ascii = text.Length <= StackLength ? stackalloc byte[text.Length] : new byte[text.Length];
        bool isRead = TryAscii(text, ascii) ? TryParse(ascii, style, out float result) : TryOther(text, style, out result);

        return isRead ? result : float.Parse(text, style, CultureInfo.InvariantCulture);
    }

    private static unsafe bool TryAscii(string text, Span<byte> ascii)
    {
        int all = 0;

        fixed (char* from = text)
        fixed (byte* to = ascii)
        {
            for (int i = 0; i < text.Length; i++)
            {
                all |= from[i];
                to[i] = (byte)from[i];
            }
        }

        return all < 0x80;
    }

    /// <summary>The text without the white space the style allows around it.</summary>
    private static ReadOnlySpan<byte> Trimmed(ReadOnlySpan<byte> text, NumberStyles style)
    {
        int start = 0;
        int end = text.Length;

        while ((style & NumberStyles.AllowLeadingWhite) != 0 && start < end && IsWhite(text[start]))
        {
            start++;
        }

        while ((style & NumberStyles.AllowTrailingWhite) != 0 && start < end && IsWhite(text[end - 1]))
        {
            end--;
        }

        return text[start..end];
    }

    private static bool IsWhite(byte character) => character is (byte)' ' or (>= (byte)'\t' and <= (byte)'\r');

    private static string FromAscii(ReadOnlySpan<byte> text)
    {
        char[] characters = new char[text.Length];

        for (int i = 0; i < characters.Length; i++)
        {
            characters[i] = (char)text[i];
        }

        return new string(characters);
    }

    // ---- what is not plain digits ----

    private static bool TryOther(string text, NumberStyles style, out double result)
    {
        if (!double.TryParse(text, style, CultureInfo.InvariantCulture, out result))
        {
            if (FindSymbol(text) is { } symbol)
            {
                result = symbol;
                return true;
            }

            if (!IsTooLarge(text, style))
            {
                return false;
            }
        }

        if (Bare(text) is { } bare && Digits.TryRead(bare, out Digits digits))
        {
            result = ToDouble(digits, bare);
        }

        return true;
    }

    private static bool TryOther(string text, NumberStyles style, out float result)
    {
        if (!float.TryParse(text, style, CultureInfo.InvariantCulture, out result))
        {
            if (FindSymbol(text) is { } symbol)
            {
                result = (float)symbol;
                return true;
            }

            if (!IsTooLarge(text, style))
            {
                return false;
            }
        }

        if (Bare(text) is { } bare && Digits.TryRead(bare, out Digits digits))
        {
            result = ToSingle(digits, bare);
        }

        return true;
    }

    /// <summary>
    /// Whether a text the runtime's parser refuses is a number all the same, too large for the type: .NET Framework says
    /// so with its exception. A text that is no number is refused without one where it has no digit.
    /// </summary>
    private static bool IsTooLarge(string text, NumberStyles style)
    {
        if (!HasDigit(text))
        {
            return false;
        }

        try
        {
            double.Parse(text, style, CultureInfo.InvariantCulture);
            return true;
        }
        catch (OverflowException)
        {
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>The digits, signs, point and exponent of a text the runtime has taken for a number, without what stands around and between them; null for a symbol.</summary>
    private static byte[]? Bare(string text)
        => HasDigit(text) ? [.. text.Where(static c => c is (>= '0' and <= '9') or '-' or '+' or '.' or 'e' or 'E').Select(static c => (byte)c)] : null;

    /// <summary>
    /// The symbols for not-a-number and infinity as newer runtimes read them:
    /// without regard to case, with white space around, and with a plus or
    /// minus sign in front of NaN and Infinity (the sign of NaN is dropped).
    /// .NET Framework reads only the exact spellings.
    /// </summary>
    private static double? FindSymbol(string text)
    {
        string symbol = text.Trim();
        bool negative = symbol.StartsWith("-", StringComparison.Ordinal);

        if (negative || symbol.StartsWith("+", StringComparison.Ordinal))
        {
            symbol = symbol.Substring(1);
        }

        return string.Equals(symbol, "NaN", StringComparison.OrdinalIgnoreCase) ? double.NaN
            : !string.Equals(symbol, "Infinity", StringComparison.OrdinalIgnoreCase) ? null
            : negative ? double.NegativeInfinity : double.PositiveInfinity;
    }

    private static bool HasDigit(string text)
    {
        foreach (char c in text)
        {
            if (c is >= '0' and <= '9')
            {
                return true;
            }
        }

        return false;
    }

    // ---- digits to a number ----

    /// <summary>The digits of a text as a whole number times a power of ten.</summary>
    private readonly struct Digits
    {
        /// <summary>The most digits that always fit the whole number.</summary>
        private const int Most = 19;

        /// <summary>An exponent beyond this makes any text that fits in memory zero or infinite.</summary>
        private const long LargestExponent = 1L << 40;

        private Digits(ulong value, int count, long exponent, long lastExponent, bool isCut, bool isNegative)
        {
            Value = value;
            Count = count;
            Exponent = exponent;
            LastExponent = lastExponent;
            IsCut = isCut;
            IsNegative = isNegative;
        }

        /// <summary>The first digits, zeros in front left out: 19 of them at most.</summary>
        public ulong Value { get; }

        /// <summary>How many digits <see cref="Value"/> has; 0 for a zero.</summary>
        public int Count { get; }

        /// <summary>The power of ten of the last digit of <see cref="Value"/>.</summary>
        public long Exponent { get; }

        /// <summary>The power of ten of the last digit of the text.</summary>
        public long LastExponent { get; }

        /// <summary>Whether a digit that is not zero comes after those of <see cref="Value"/>.</summary>
        public bool IsCut { get; }

        public bool IsNegative { get; }

        /// <summary>Reads an optional sign, digits with an optional point among them, and an optional exponent; false for any other text.</summary>
        public static unsafe bool TryRead(ReadOnlySpan<byte> characters, out Digits digits)
        {
            // An index into a span is checked by code of its own on .NET Framework, which takes longer than the rest of the loop.
            fixed (byte* text = characters)
            {
                return TryRead(text, characters.Length, out digits);
            }
        }

        private static unsafe bool TryRead(byte* text, int length, out Digits digits)
        {
            digits = default;
            int index = 0;
            bool negative = false;

            if (length > 0 && text[0] is (byte)'-' or (byte)'+')
            {
                negative = text[0] == (byte)'-';
                index = 1;
            }

            ulong value = 0;
            int count = 0;
            int read = 0;
            int left = 0;
            int point = -1;
            bool cut = false;

            for (; index < length; index++)
            {
                uint digit = (uint)(text[index] - '0');

                if (digit <= 9)
                {
                    read++;

                    if (count == Most)
                    {
                        left++;
                        cut |= digit != 0;
                    }
                    else if (digit != 0 || count > 0)
                    {
                        value = (value * 10) + digit;
                        count++;
                    }
                }
                else if (text[index] == (byte)'.' && point < 0)
                {
                    point = read;
                }
                else
                {
                    break;
                }
            }

            if (read == 0)
            {
                return false;
            }

            long exponent = 0;

            if (index < length && !TryReadExponent(text + index, length - index, out exponent))
            {
                return false;
            }

            long last = exponent - (point < 0 ? 0 : read - point);
            digits = new Digits(value, count, last + left, last, cut, negative);
            return true;
        }

        private static unsafe bool TryReadExponent(byte* text, int length, out long exponent)
        {
            exponent = 0;

            if (text[0] is not ((byte)'e' or (byte)'E'))
            {
                return false;
            }

            int index = length > 1 && text[1] is (byte)'-' or (byte)'+' ? 2 : 1;
            bool negative = index == 2 && text[1] == (byte)'-';

            if (index == length)
            {
                return false;
            }

            for (; index < length; index++)
            {
                uint digit = (uint)(text[index] - '0');

                if (digit > 9)
                {
                    return false;
                }

                exponent = Math.Min((exponent * 10) + digit, LargestExponent);
            }

            exponent = negative ? -exponent : exponent;
            return true;
        }
    }

    /// <summary>How a type keeps a number.</summary>
    /// <param name="Bits">The bits of the mantissa, the highest one included, which is not kept.</param>
    /// <param name="Least">The power of two of the last bit of the smallest numbers.</param>
    /// <param name="Infinity">The exponent field of infinity.</param>
    private readonly record struct Layout(int Bits, int Least, int Infinity);

    private static readonly Layout OfDouble = new(53, -1074, 0x7FF);
    private static readonly Layout OfSingle = new(24, -149, 0xFF);

    /// <summary>The powers of ten a double holds exactly.</summary>
    private static readonly double[] ExactPowers =
    [
        1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16, 1e17, 1e18, 1e19, 1e20, 1e21, 1e22,
    ];

    /// <summary>The largest power of ten that is exact in 24 bits.</summary>
    private const int LargestSinglePower = 10;

    private static double ToDouble(in Digits digits, ReadOnlySpan<byte> text)
    {
        // A whole number and a power of ten that are both exact: their product or quotient is rounded once.
        if (!digits.IsCut && digits.Value <= 1UL << 53 && Math.Abs(digits.Exponent) < ExactPowers.Length)
        {
            double value = digits.Value;
            value = digits.Exponent < 0 ? value / ExactPowers[-digits.Exponent] : value * ExactPowers[digits.Exponent];
            return digits.IsNegative ? -value : value;
        }

        long bits = (long)Round(digits, text, OfDouble);
        return BitConverter.Int64BitsToDouble(digits.IsNegative ? bits | long.MinValue : bits);
    }

    private static unsafe float ToSingle(in Digits digits, ReadOnlySpan<byte> text)
    {
        // As for a double: of two numbers of 24 bits the 53 bits of a double are enough for rounding them again to change nothing.
        if (!digits.IsCut && digits.Value <= 1UL << 24 && Math.Abs(digits.Exponent) <= LargestSinglePower)
        {
            double value = digits.Value;
            value = digits.Exponent < 0 ? value / ExactPowers[-digits.Exponent] : value * ExactPowers[digits.Exponent];
            return (float)(digits.IsNegative ? -value : value);
        }

        int bits = (int)Round(digits, text, OfSingle);
        bits = digits.IsNegative ? bits | int.MinValue : bits;
        return *(float*)&bits;
    }

    /// <summary>The bits of the number nearest to the digits, without its sign.</summary>
    /// <remarks>
    /// The digits are multiplied by the first 64 bits of the power of ten. The upper half of the product is off by a few
    /// units at most, which is far less than the last bit that is kept: it says how to round, unless it lies within those units of
    /// the middle between two numbers. Then the product says it where it is exact, and else the digits are compared with that
    /// middle in whole numbers.
    /// </remarks>
    private static ulong Round(in Digits digits, ReadOnlySpan<byte> text, Layout layout)
    {
        ulong infinity = (ulong)layout.Infinity << (layout.Bits - 1);

        // The power of ten above the number. Outside these limits it is beyond any double.
        long above = digits.Exponent + digits.Count;

        if (digits.Count == 0 || above < Powers.Least + 19)
        {
            return 0;
        }

        if (above > Powers.Most)
        {
            return infinity;
        }

        int power = (int)digits.Exponent;
        int shift = LeadingZeros(digits.Value);
        ulong whole = digits.Value << shift;
        ulong product = High(whole, Powers.Of(power));

        // The number is from the product up to less than this many units above it: one for the power, one for the lower half
        // of the product, and what digits that are cut off can add.
        ulong off = 2 + (digits.IsCut ? (1UL << shift) + 1 : 0);

        // The powers of two of the lowest bit of the product, and of the last bit that is kept.
        int lowest = Powers.Exponent(power) + 64 - shift;
        int last = Math.Max(lowest + 64 - LeadingZeros(product) - layout.Bits, layout.Least);
        int dropped = last - lowest;

        if (dropped > 65)
        {
            return 0;
        }

        ulong kept = 0;
        int side = 0;

        if (dropped < 64)
        {
            ulong half = 1UL << (dropped - 1);
            ulong rest = product & ((half << 1) - 1);
            kept = product >> dropped;
            side = rest > half ? 1 : rest + off <= half ? -1 : 0;
        }

        if (side == 0)
        {
            side = !digits.IsCut && power is >= 0 and <= Powers.MostExact && dropped < 64
                ? CompareWithMiddle(product << (64 - dropped), unchecked(whole * Powers.Of(power)))
                : CompareWithMiddle(digits, text, kept, last - 1);
            side = side == 0 && (kept & 1) == 1 ? 1 : side;
        }

        if (side > 0)
        {
            kept++;
        }

        // A mantissa that is rounded up to one bit more carries into the exponent, which is what the number is.
        return Math.Min(kept + ((ulong)(last - layout.Least) << (layout.Bits - 1)), infinity);
    }

    /// <summary>Compares what an exact product has below the last bit that is kept with the middle, which is its highest bit alone.</summary>
    private static int CompareWithMiddle(ulong rest, ulong lower)
        => rest == 1UL << 63 ? lower == 0 ? 0 : 1 : rest.CompareTo(1UL << 63);

    /// <summary>The most digits that are compared: the middle between two doubles has 768 at most, so of those after them only whether they are zero matters.</summary>
    private const int MostCompared = 800;

    /// <summary>Compares the number in the text with the middle after <paramref name="kept"/>, which is (2 kept + 1) times two to the power of <paramref name="exponent"/>.</summary>
    private static int CompareWithMiddle(in Digits digits, ReadOnlySpan<byte> text, ulong kept, int exponent)
    {
        char[] first = new char[MostCompared + 1];
        int count = 0;
        long after = 0;
        bool more = false;

        foreach (byte character in text)
        {
            if (character is (byte)'e' or (byte)'E')
            {
                break;
            }

            if (character is < (byte)'0' or > (byte)'9' || (count == 0 && character == (byte)'0'))
            {
                continue;
            }

            if (count < MostCompared)
            {
                first[count++] = (char)character;
            }
            else
            {
                after++;
                more |= character != (byte)'0';
            }
        }

        if (more)
        {
            // Stands for all that comes after: it is more than nothing and less than one of the last digit.
            first[count++] = '1';
            after--;
        }

        BigInteger number = BigInteger.Parse(new string(first, 0, count), NumberStyles.None, CultureInfo.InvariantCulture);
        BigInteger middle = (new BigInteger(kept) << 1) + 1;
        int power = (int)(digits.LastExponent + after);

        if (power > 0)
        {
            number *= BigInteger.Pow(10, power);
        }
        else
        {
            middle *= BigInteger.Pow(10, -power);
        }

        if (exponent > 0)
        {
            middle <<= exponent;
        }
        else
        {
            number <<= -exponent;
        }

        return number.CompareTo(middle);
    }

    /// <summary>The upper half of the product of two numbers.</summary>
    private static ulong High(ulong left, ulong right)
    {
        ulong leftLow = (uint)left;
        ulong leftHigh = left >> 32;
        ulong rightLow = (uint)right;
        ulong rightHigh = right >> 32;

        ulong middle = (leftHigh * rightLow) + ((leftLow * rightLow) >> 32);
        ulong other = (leftLow * rightHigh) + (uint)middle;
        return (leftHigh * rightHigh) + (middle >> 32) + (other >> 32);
    }

    /// <summary>How many zero bits are above the highest one of a number that is not zero.</summary>
    private static int LeadingZeros(ulong value)
    {
        int zeros = 0;

        for (int bits = 32; bits > 0; bits >>= 1)
        {
            if (value >> (64 - bits) == 0)
            {
                value <<= bits;
                zeros += bits;
            }
        }

        return zeros;
    }

    /// <summary>The powers of ten that digits are multiplied by, each as its first 64 bits, cut off, and a power of two.</summary>
    private static class Powers
    {
        /// <summary>The smallest power: a number whose first digit is 19 places above it is less than half of the smallest double.</summary>
        public const int Least = -345;

        /// <summary>A number from this power up is more than any double.</summary>
        public const int Most = 310;

        /// <summary>The powers from 0 to this one are whole in 64 bits, and a product with one is exact.</summary>
        public const int MostExact = 27;

        private static readonly ulong[] First = new ulong[Most - Least + 1];
        private static readonly short[] Exponents = new short[Most - Least + 1];

        static Powers()
        {
            // Enough bits for the smallest power to have its first 64.
            const int scale = 1280;
            BigInteger power = BigInteger.One;

            for (int i = 0; i <= Most; i++)
            {
                Keep(i, power, 0);
                power *= 10;
            }

            power = BigInteger.One;

            for (int i = 1; i <= -Least; i++)
            {
                power *= 10;
                Keep(-i, (BigInteger.One << scale) / power, scale);
            }
        }

        public static ulong Of(int power) => First[power - Least];

        /// <summary>The power of two of the last of the 64 bits.</summary>
        public static int Exponent(int power) => Exponents[power - Least];

        private static void Keep(int power, BigInteger value, int scale)
        {
            // Lowest byte first, with a zero byte at the end where the highest bit is set.
            byte[] bytes = value.ToByteArray();
            int length = bytes[^1] == 0 ? bytes.Length - 1 : bytes.Length;
            ulong first = 0;

            // Nine bytes have the 64 bits whatever the highest bit of the first one is.
            for (int i = 1; i <= 8; i++)
            {
                first = (first << 8) | (i <= length ? bytes[length - i] : 0u);
            }

            int shift = LeadingZeros(first);

            if (shift > 0)
            {
                first = (first << shift) | (uint)((length > 8 ? bytes[length - 9] : 0) >> (8 - shift));
            }

            First[power - Least] = first;
            Exponents[power - Least] = (short)(((length - 8) * 8) - shift - scale);
        }
    }
}
#endif
