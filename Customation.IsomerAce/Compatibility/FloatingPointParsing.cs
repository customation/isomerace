#if NETSTANDARD2_0
using System.Globalization;

namespace Customation.IsomerAce;

/// <summary>
/// Floating-point text as newer runtimes read it. .NET Framework reports a
/// number too large for the type as a failure, where newer runtimes give
/// infinity, and it reads "-0" as a positive zero where they keep the sign. It
/// also reads NaN and Infinity only in their exact spelling.
/// </summary>
internal static class FloatingPointParsing
{
    public static bool TryParse(string text, NumberStyles style, IFormatProvider? provider, out double result)
    {
        if (double.TryParse(text, style, provider, out result))
        {
            if (result == 0 && IsNegative(text, provider))
            {
                result = -0.0;
            }

            return true;
        }

        if (FindSymbol(text, provider) is { } symbol)
        {
            result = symbol switch
            {
                Symbol.NaN => double.NaN,
                Symbol.PositiveInfinity => double.PositiveInfinity,
                _ => double.NegativeInfinity,
            };
            return true;
        }

        if (!HasDigit(text))
        {
            return false;
        }

        // The runtime's own parser says which of the two it was.
        try
        {
            result = double.Parse(text, style, provider);
            return true;
        }
        catch (OverflowException)
        {
            result = IsNegative(text, provider) ? double.NegativeInfinity : double.PositiveInfinity;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static bool TryParse(string text, NumberStyles style, IFormatProvider? provider, out float result)
    {
        if (float.TryParse(text, style, provider, out result))
        {
            if (result == 0 && IsNegative(text, provider))
            {
                result = -0.0f;
            }

            return true;
        }

        if (FindSymbol(text, provider) is { } symbol)
        {
            result = symbol switch
            {
                Symbol.NaN => float.NaN,
                Symbol.PositiveInfinity => float.PositiveInfinity,
                _ => float.NegativeInfinity,
            };
            return true;
        }

        if (!HasDigit(text))
        {
            return false;
        }

        try
        {
            result = float.Parse(text, style, provider);
            return true;
        }
        catch (OverflowException)
        {
            result = IsNegative(text, provider) ? float.NegativeInfinity : float.PositiveInfinity;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>The value of the text, or the exception the runtime's parser throws for it.</summary>
    public static double Parse(string text, NumberStyles style, IFormatProvider? provider)
        => TryParse(text, style, provider, out double result) ? result : double.Parse(text, style, provider);

    /// <summary>The value of the text, or the exception the runtime's parser throws for it.</summary>
    public static float ParseSingle(string text, NumberStyles style, IFormatProvider? provider)
        => TryParse(text, style, provider, out float result) ? result : float.Parse(text, style, provider);

    private enum Symbol
    {
        NaN,
        PositiveInfinity,
        NegativeInfinity,
    }

    /// <summary>
    /// The symbols for not-a-number and infinity as newer runtimes read them:
    /// without regard to case, with white space around, and with a plus or
    /// minus sign in front of NaN and Infinity (the sign of NaN is dropped).
    /// .NET Framework reads only the exact spellings.
    /// </summary>
    private static Symbol? FindSymbol(string text, IFormatProvider? provider)
    {
        NumberFormatInfo info = NumberFormatInfo.GetInstance(provider);
        string trimmed = text.Trim();

        if (Same(trimmed, info.PositiveInfinitySymbol))
        {
            return Symbol.PositiveInfinity;
        }

        if (Same(trimmed, info.NegativeInfinitySymbol))
        {
            return Symbol.NegativeInfinity;
        }

        if (Same(trimmed, info.NaNSymbol))
        {
            return Symbol.NaN;
        }

        if (trimmed.StartsWith(info.PositiveSign, StringComparison.OrdinalIgnoreCase))
        {
            string rest = trimmed.Substring(info.PositiveSign.Length);
            return Same(rest, info.PositiveInfinitySymbol) ? Symbol.PositiveInfinity
                : Same(rest, info.NaNSymbol) ? Symbol.NaN
                : null;
        }

        if (trimmed.StartsWith(info.NegativeSign, StringComparison.OrdinalIgnoreCase))
        {
            string rest = trimmed.Substring(info.NegativeSign.Length);
            return Same(rest, info.PositiveInfinitySymbol) ? Symbol.NegativeInfinity
                : Same(rest, info.NaNSymbol) ? Symbol.NaN
                : null;
        }

        return null;
    }

    private static bool Same(string text, string symbol) => string.Equals(text, symbol, StringComparison.OrdinalIgnoreCase);

    private static bool IsNegative(string text, IFormatProvider? provider)
        => text.TrimStart().StartsWith(NumberFormatInfo.GetInstance(provider).NegativeSign, StringComparison.Ordinal);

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
}
#endif
