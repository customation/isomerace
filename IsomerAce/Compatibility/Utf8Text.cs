#if NETSTANDARD2_0
using System.Globalization;
using System.Text;

namespace System.Text
{
    /// <summary>The checks on ASCII bytes that this runtime has no class for.</summary>
    internal static class Ascii
    {
        /// <summary>
        /// Whether two ASCII texts are the same when letters are taken without
        /// case. A byte that is not ASCII makes the answer false.
        /// </summary>
        public static bool EqualsIgnoreCase(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                byte a = left[i];
                byte b = right[i];
                if ((a | b) >= 0x80)
                {
                    return false;
                }

                // Different bytes are the same letter only when they differ in case.
                if (a != b && ((a | 0x20) != (b | 0x20) || (uint)((a | 0x20) - 'a') > 'z' - 'a'))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

namespace IsomerAce
{
    /// <summary>
    /// Parsing and decoding straight from UTF-8 bytes, which this runtime can
    /// only do through strings. A plain whole number is read from the bytes, and
    /// so is a float or double, which are read in the invariant culture alone
    /// (<see cref="FloatingPointParsing"/>); anything else is turned into a string
    /// and goes to the parser with the same number styles and culture, so the
    /// result is the one the string gives. Text with a byte above 127 is no number in any style.
    /// </summary>
    internal static class Utf8Text
    {
        /// <summary>The most digits a number read from the bytes may have: 18 always fit a long.</summary>
        private const int MaxPlainDigits = 18;

        extension(byte)
        {
            public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out byte result)
            {
                if (TryPlain(utf8Text, signed: false, out long value))
                {
                    result = value <= byte.MaxValue ? (byte)value : default;
                    return value <= byte.MaxValue;
                }

                string? text = AsciiString(utf8Text);
                result = default;
                return text != null && byte.TryParse(text, style, provider, out result);
            }
        }

        extension(short)
        {
            public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out short result)
            {
                if (TryPlain(utf8Text, signed: true, out long value))
                {
                    bool fits = value is >= short.MinValue and <= short.MaxValue;
                    result = fits ? (short)value : default;
                    return fits;
                }

                string? text = AsciiString(utf8Text);
                result = default;
                return text != null && short.TryParse(text, style, provider, out result);
            }
        }

        extension(int)
        {
            public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out int result)
            {
                if (TryPlain(utf8Text, signed: true, out long value))
                {
                    bool fits = value is >= int.MinValue and <= int.MaxValue;
                    result = fits ? (int)value : default;
                    return fits;
                }

                string? text = AsciiString(utf8Text);
                result = default;
                return text != null && int.TryParse(text, style, provider, out result);
            }
        }

        extension(long)
        {
            public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out long result)
            {
                if (TryPlain(utf8Text, signed: true, out result))
                {
                    return true;
                }

                string? text = AsciiString(utf8Text);
                result = default;
                return text != null && long.TryParse(text, style, provider, out result);
            }
        }

        extension(float)
        {
            public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out float result)
            {
                result = default;
                return IsAscii(utf8Text) && FloatingPointParsing.TryParse(utf8Text, style, out result);
            }
        }

        extension(double)
        {
            public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out double result)
            {
                result = default;
                return IsAscii(utf8Text) && FloatingPointParsing.TryParse(utf8Text, style, out result);
            }
        }

        extension(decimal)
        {
            public static bool TryParse(ReadOnlySpan<byte> utf8Text, NumberStyles style, IFormatProvider? provider, out decimal result)
            {
                string? text = AsciiString(utf8Text);
                result = default;
                return text != null && decimal.TryParse(text, style, provider, out result);
            }
        }

        extension(Guid)
        {
            public static bool TryParse(ReadOnlySpan<char> input, out Guid result) => Guid.TryParse(input.ToString(), out result);
        }

        extension(DateTime)
        {
            public static bool TryParse(ReadOnlySpan<char> s, IFormatProvider? provider, DateTimeStyles styles, out DateTime result)
            {
                // .NET Framework throws for a fraction that rounds up past the last tick of 9999-12-31; .NET reports a failure.
                try
                {
                    return DateTime.TryParse(s.ToString(), provider, styles, out result);
                }
                catch (ArgumentOutOfRangeException)
                {
                    result = default;
                    return false;
                }
            }
        }

        extension(DateTimeOffset)
        {
            public static bool TryParse(ReadOnlySpan<char> input, IFormatProvider? formatProvider, DateTimeStyles styles, out DateTimeOffset result)
            {
                // As for DateTime.
                try
                {
                    return DateTimeOffset.TryParse(input.ToString(), formatProvider, styles, out result);
                }
                catch (ArgumentOutOfRangeException)
                {
                    result = default;
                    return false;
                }
            }
        }

        /// <summary>
        /// The date in the text, or the exception newer runtimes throw: a
        /// FormatException also for a fraction that rounds up past the last tick
        /// of 9999-12-31, where .NET Framework throws ArgumentOutOfRangeException.
        /// </summary>
        public static DateTime ParseDateTime(string text, IFormatProvider? provider, DateTimeStyles styles)
        {
            try
            {
                return DateTime.Parse(text, provider, styles);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new FormatException($"String '{text}' was not recognized as a valid DateTime.", exception);
            }
        }

        /// <summary>As <see cref="ParseDateTime"/>, for a date with an offset.</summary>
        public static DateTimeOffset ParseDateTimeOffset(string text, IFormatProvider? provider, DateTimeStyles styles)
        {
            try
            {
                return DateTimeOffset.Parse(text, provider, styles);
            }
            catch (ArgumentOutOfRangeException exception)
            {
                throw new FormatException($"String '{text}' was not recognized as a valid DateTime.", exception);
            }
        }

        extension(TimeSpan)
        {
            public static bool TryParse(ReadOnlySpan<char> input, IFormatProvider? formatProvider, out TimeSpan result)
                => TimeSpan.TryParse(input.ToString(), formatProvider, out result);
        }

        extension(string)
        {
            public static string Concat(ReadOnlySpan<char> str0, ReadOnlySpan<char> str1) => string.Concat(str0.ToString(), str1.ToString());
        }

        extension(ReadOnlySpan<byte> span)
        {
            /// <summary>The span without the given bytes at either end.</summary>
            public ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> trimElements)
            {
                int start = 0;
                int end = span.Length;
                while (start < end && trimElements.IndexOf(span[start]) >= 0)
                {
                    start++;
                }

                while (end > start && trimElements.IndexOf(span[end - 1]) >= 0)
                {
                    end--;
                }

                return span[start..end];
            }
        }

        extension(Encoding encoding)
        {
            public unsafe string GetString(ReadOnlySpan<byte> bytes)
            {
                if (bytes.IsEmpty)
                {
                    return "";
                }

                fixed (byte* pointer = bytes)
                {
                    return encoding.GetString(pointer, bytes.Length);
                }
            }

            public unsafe int GetChars(ReadOnlySpan<byte> bytes, Span<char> chars)
            {
                if (bytes.IsEmpty)
                {
                    return 0;
                }

                fixed (byte* source = bytes)
                fixed (char* target = chars)
                {
                    return encoding.GetChars(source, bytes.Length, target, chars.Length);
                }
            }

            public unsafe int GetByteCount(ReadOnlySpan<char> chars)
            {
                if (chars.IsEmpty)
                {
                    return 0;
                }

                fixed (char* pointer = chars)
                {
                    return encoding.GetByteCount(pointer, chars.Length);
                }
            }

            public unsafe int GetBytes(ReadOnlySpan<char> chars, Span<byte> bytes)
            {
                if (chars.IsEmpty)
                {
                    return 0;
                }

                fixed (char* source = chars)
                fixed (byte* target = bytes)
                {
                    return encoding.GetBytes(source, chars.Length, target, bytes.Length);
                }
            }
        }

        /// <summary>
        /// A whole number as it is usually written: digits, with a minus sign
        /// when <paramref name="signed"/>, and no more than 18 of them. False
        /// when the text is anything else, which is then for the general parser.
        /// </summary>
        private static bool TryPlain(ReadOnlySpan<byte> text, bool signed, out long value)
        {
            value = 0;
            int index = 0;
            bool negative = false;
            if (signed && text.Length > 0 && text[0] == (byte)'-')
            {
                negative = true;
                index = 1;
            }

            int digits = text.Length - index;
            if (digits is < 1 or > MaxPlainDigits)
            {
                return false;
            }

            long number = 0;
            for (; index < text.Length; index++)
            {
                uint digit = (uint)(text[index] - '0');
                if (digit > 9)
                {
                    return false;
                }

                number = (number * 10) + digit;
            }

            value = negative ? -number : number;
            return true;
        }

        private static bool IsAscii(ReadOnlySpan<byte> text)
        {
            foreach (byte b in text)
            {
                if (b >= 0x80)
                {
                    return false;
                }
            }

            return true;
        }

        private static unsafe string? AsciiString(ReadOnlySpan<byte> text)
        {
            if (text.IsEmpty)
            {
                return "";
            }

            if (!IsAscii(text))
            {
                return null;
            }

            fixed (byte* pointer = text)
            {
                return Encoding.ASCII.GetString(pointer, text.Length);
            }
        }
    }
}
#endif
