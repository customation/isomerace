#if NETSTANDARD2_0
using System.Text;

namespace Customation.IsomerAce;

/// <summary>The members of <see cref="string"/> that newer runtimes have and this one lacks.</summary>
internal static class StringMembers
{
    extension(string text)
    {
        public bool Contains(char value) => text.IndexOf(value) >= 0;

        public bool Contains(string value, StringComparison comparisonType) => text.IndexOf(value, comparisonType) >= 0;

        public int IndexOf(char value, StringComparison comparisonType)
            => comparisonType == StringComparison.Ordinal ? text.IndexOf(value) : text.IndexOf(value.ToString(), comparisonType);

        public int GetHashCode(StringComparison comparisonType)
            => comparisonType switch
            {
                StringComparison.CurrentCulture => StringComparer.CurrentCulture.GetHashCode(text),
                StringComparison.CurrentCultureIgnoreCase => StringComparer.CurrentCultureIgnoreCase.GetHashCode(text),
                StringComparison.InvariantCulture => StringComparer.InvariantCulture.GetHashCode(text),
                StringComparison.InvariantCultureIgnoreCase => StringComparer.InvariantCultureIgnoreCase.GetHashCode(text),
                StringComparison.Ordinal => StringComparer.Ordinal.GetHashCode(text),
                StringComparison.OrdinalIgnoreCase => StringComparer.OrdinalIgnoreCase.GetHashCode(text),
                _ => throw new ArgumentException("The string comparison type is not supported.", nameof(comparisonType)),
            };

        /// <summary>Every <paramref name="oldValue"/> in the text replaced, found by the comparison given.</summary>
        public string Replace(string oldValue, string? newValue, StringComparison comparisonType)
        {
            ArgumentNullException.ThrowIfNull(oldValue);
            if (comparisonType == StringComparison.Ordinal)
            {
                return text.Replace(oldValue, newValue);
            }

            if (oldValue.Length == 0)
            {
                throw new ArgumentException("The string cannot be of zero length.", nameof(oldValue));
            }

            StringBuilder result = new();
            int start = 0;
            int found;
            while ((found = text.IndexOf(oldValue, start, comparisonType)) >= 0)
            {
                result.Append(text, start, found - start).Append(newValue);
                start = found + oldValue.Length;
            }

            return start == 0 ? text : result.Append(text, start, text.Length - start).ToString();
        }
    }

    extension(string)
    {
        /// <summary>The text of an interpolated string, formatted with <paramref name="provider"/>.</summary>
        public static string Create(IFormatProvider? provider, FormattableString text) => text.ToString(provider);
    }
}
#endif
