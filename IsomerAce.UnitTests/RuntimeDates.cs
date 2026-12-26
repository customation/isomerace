#if !NET
namespace System
{
    /// <summary>
    /// What a runtime newer than .NET Framework has, for the build of the library that knows these types by their
    /// names alone: the default text of the framework's own, which is no ISO 8601, and the text of a format.
    /// </summary>
    internal readonly struct DateOnly(DateTime date) : IFormattable
    {
        public DateOnly(int year, int month, int day)
            : this(new DateTime(year, month, day))
        {
        }

        public int Year => date.Year;

        public int Month => date.Month;

        public int Day => date.Day;

        public string ToString(string? format, IFormatProvider? formatProvider) => date.ToString(format ?? "MM/dd/yyyy", formatProvider);

        public static DateOnly Parse(string s, IFormatProvider? provider) => new(DateTime.Parse(s, provider));
    }

    /// <summary>As <see cref="DateOnly"/>.</summary>
    internal readonly struct TimeOnly(DateTime time) : IFormattable
    {
        public TimeOnly(long ticks)
            : this(new DateTime(ticks))
        {
        }

        public long Ticks => time.TimeOfDay.Ticks;

        public string ToString(string? format, IFormatProvider? formatProvider) => time.ToString(format ?? "HH:mm", formatProvider);

        public static TimeOnly Parse(string s, IFormatProvider? provider) => new(DateTime.Parse(s, provider));
    }

    /// <summary>As <see cref="DateOnly"/>: a number with a property that does not say what number it is.</summary>
    internal readonly struct Half(float value) : IFormattable
    {
        public int Sign => Math.Sign(value);

        public static explicit operator Half(double value) => new(Math.Abs(value) >= 65520 ? (float)(value / 0.0) : (float)value);

        public static explicit operator double(Half value) => value.ToSingle();

        private float ToSingle() => value;

        public string ToString(string? format, IFormatProvider? formatProvider) => value.ToString(format, formatProvider);
    }

    /// <summary>As <see cref="Half"/>.</summary>
    internal readonly struct Int128(System.Numerics.BigInteger value) : IFormattable
    {
        public bool IsEven => value.IsEven;

        public static Int128 Parse(string s, System.Globalization.NumberStyles style, IFormatProvider? provider) => new(System.Numerics.BigInteger.Parse(s, style, provider));

        public string ToString(string? format, IFormatProvider? formatProvider) => value.ToString(format, formatProvider);
    }
}

namespace System.Text
{
    /// <summary>As <see cref="DateOnly"/>: a character, made from its number or a char, with properties that are no columns.</summary>
    internal readonly struct Rune(int value) : IFormattable
    {
        public Rune(char value)
            : this((int)value)
        {
        }

        public int Value => value;

        public bool IsAscii => value < 128;

        public override string ToString() => char.ConvertFromUtf32(value);

        string IFormattable.ToString(string? format, IFormatProvider? formatProvider) => ToString();
    }
}
#endif
