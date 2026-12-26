using System.Text;

namespace IsomerAce.Data;

/// <summary>How a CSV file is read, and how it is written: see <see cref="Csv"/>. The same options read back what they wrote.</summary>
public sealed class CsvOptions
{
    /// <summary>
    /// The character between fields: one ASCII character, not a double quote
    /// and not a line end. A comma unless set.
    /// </summary>
    public char Delimiter { get; set; } = ',';

    /// <summary>Whether the first row holds the column names, or a file that is written gets such a row. True unless set.</summary>
    public bool HasHeader { get; set; } = true;

    /// <summary>
    /// The column names, for a file without a header row. With
    /// <see cref="HasHeader"/> true these names replace the header's, and the
    /// header row is still skipped. Every row must then have this many fields.
    /// In a file that is written these names replace the source's in the header,
    /// one for each column; they are the header of dictionaries of which there are none,
    /// and one name is the column of single values.
    /// </summary>
    public IReadOnlyList<string>? Columns { get; set; }

    /// <summary>
    /// The encoding of the file. When null the file is UTF-8, unless it starts
    /// with a byte order mark for UTF-16 (little or big endian). A file that is
    /// not valid UTF-8 and has no mark is an error until its encoding is named here.
    /// A file that is written is UTF-8 without a mark when null, and otherwise in
    /// this encoding, with its mark if it has one: <c>Encoding.UTF8</c> writes one.
    /// </summary>
    public Encoding? Encoding { get; set; }
}
