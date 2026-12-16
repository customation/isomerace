using System.Text;

namespace Customation.IsomerAce.Data;

/// <summary>How a CSV file is read: see <see cref="Csv"/>.</summary>
public sealed class CsvOptions
{
    /// <summary>
    /// The character between fields: one ASCII character, not a double quote
    /// and not a line end. A comma unless set.
    /// </summary>
    public char Delimiter { get; set; } = ',';

    /// <summary>Whether the first row holds the column names. True unless set.</summary>
    public bool HasHeader { get; set; } = true;

    /// <summary>
    /// The column names, for a file without a header row. With
    /// <see cref="HasHeader"/> true these names replace the header's, and the
    /// header row is still skipped. Every row must then have this many fields.
    /// </summary>
    public IReadOnlyList<string>? Columns { get; set; }

    /// <summary>
    /// The encoding of the file. When null the file is UTF-8, unless it starts
    /// with a byte order mark for UTF-16 (little or big endian). A file that is
    /// not valid UTF-8 and has no mark is an error until its encoding is named here.
    /// </summary>
    public Encoding? Encoding { get; set; }
}
