using System.Buffers;
using System.Text;

namespace IsomerAce.Data;

/// <summary>
/// How a CSV output writes: the options as they are when the output is made, checked, so that a later
/// change of them changes nothing. One serves every call of its output.
/// </summary>
internal sealed class CsvFormat
{
    /// <summary>The format without options, for the outputs that are given none.</summary>
    public static readonly CsvFormat Default = new(new CsvOptions());

    /// <exception cref="ArgumentException">The options are not valid.</exception>
    public CsvFormat(CsvOptions options)
    {
        (Delimiter, IReadOnlyList<string>? columns) = CsvReader.Check(options);
        Stops = SearchValues.Create([Delimiter, (byte)'"', (byte)'\r', (byte)'\n']);
        DelimiterInValues = char.IsLetterOrDigit((char)Delimiter) || "+-.: ".Contains((char)Delimiter);
        HasHeader = options.HasHeader;
        Columns = columns is null ? null : [.. columns];

        if (options.Encoding is { } encoding)
        {
            HasMark = encoding.GetPreamble().Length > 0;
            Encoding = encoding.CodePage == Encoding.UTF8.CodePage ? null : Strict(encoding);
        }
    }

    /// <summary>The byte between fields.</summary>
    public byte Delimiter { get; }

    /// <summary>The bytes that put a text in quotes: the delimiter, a quote and the line ends.</summary>
    public SearchValues<byte> Stops { get; }

    /// <summary>Whether a number, a date, a time, a GUID or a bool can hold the delimiter, which a comma, a semicolon, a tab and a bar never are.</summary>
    public bool DelimiterInValues { get; }

    /// <summary>Whether the first line holds the names.</summary>
    public bool HasHeader { get; }

    /// <summary>The names that replace the source's; null for the source's own.</summary>
    public string[]? Columns { get; }

    /// <summary>The encoding of what is written, which throws for a character it does not have; null for UTF-8.</summary>
    public Encoding? Encoding { get; }

    /// <summary>Whether what is written starts with a byte order mark.</summary>
    public bool HasMark { get; }

    /// <summary>
    /// The encoding without a stand-in for the characters it does not have. A stand-in can be a quote or the
    /// delimiter (a curly quote becomes a straight one), which nothing puts in quotes: the text is encoded after that.
    /// </summary>
    private static Encoding Strict(Encoding encoding)
    {
        Encoding strict = (Encoding)encoding.Clone();
        strict.EncoderFallback = EncoderFallback.ExceptionFallback;
        return strict;
    }

    /// <summary>The format the options describe, for an output of bytes in any encoding.</summary>
    /// <exception cref="ArgumentException">The options are not valid.</exception>
    public static CsvFormat Of(CsvOptions? options) => options is null ? Default : new CsvFormat(options);

    /// <summary>As <see cref="Of"/>, for an output of characters: the encoding, and its mark, mean nothing.</summary>
    /// <exception cref="ArgumentException">The options are not valid.</exception>
    public static CsvFormat OfText(CsvOptions? options)
        => options?.Encoding is null
            ? Of(options)
            : new CsvFormat(new CsvOptions { Delimiter = options.Delimiter, HasHeader = options.HasHeader, Columns = options.Columns });

    /// <summary>As <see cref="Of"/>, for an output that is UTF-8.</summary>
    /// <exception cref="ArgumentException">The options are not valid, or name an encoding that is not UTF-8.</exception>
    public static CsvFormat OfUtf8(CsvOptions? options)
    {
        CsvFormat format = Of(options);

        return format.Encoding is { } encoding
            ? throw new ArgumentException(
                $"CsvOptions.Encoding is {encoding.WebName}, and this output is UTF-8. Leave the encoding out, or write to a stream or a file.",
                nameof(options))
            : format;
    }
}
