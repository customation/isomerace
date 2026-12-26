#if NETSTANDARD2_0
using System.Buffers.Text;

namespace IsomerAce;

/// <summary>
/// Values as UTF-8 in the invariant culture, in the default format of each type, as newer runtimes write
/// them. A float and a double have digits of the library's own: the formatter this runtime has gives digits
/// that do not read back as the same number.
/// </summary>
internal static class Utf8Formatting
{
    extension(int value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
            => Utf8Formatter.TryFormat(value, utf8Destination, out bytesWritten);
    }

    extension(long value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
            => Utf8Formatter.TryFormat(value, utf8Destination, out bytesWritten);
    }

    extension(ulong value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
            => Utf8Formatter.TryFormat(value, utf8Destination, out bytesWritten);
    }

    extension(decimal value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
            => Utf8Formatter.TryFormat(value, utf8Destination, out bytesWritten);
    }

    extension(float value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
            => FloatingPointText.TryWrite(value, utf8Destination, out bytesWritten);
    }

    extension(double value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? provider = null)
            => FloatingPointText.TryWrite(value, utf8Destination, out bytesWritten);
    }

    extension(TimeSpan value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default, IFormatProvider? formatProvider = null)
            => Utf8Formatter.TryFormat(value, utf8Destination, out bytesWritten);
    }

    extension(Guid value)
    {
        public bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format = default)
            => Utf8Formatter.TryFormat(value, utf8Destination, out bytesWritten);
    }
}
#endif
