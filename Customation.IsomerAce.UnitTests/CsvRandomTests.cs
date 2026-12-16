using Customation.IsomerAce.Data;
using System.Text;
using System.Text.RegularExpressions;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Reads generated CSV texts through the reader, with the stream cut into
/// pieces of every size, and compares each row, field and line number with a
/// plain reference parser that follows the format rules one character at a time.
/// </summary>
public sealed class CsvRandomTests
{
    private const int FilesPerSeed = 300;

    private static readonly int[] ChunkSizes = [1, 2, 3, 7, 31, 32, 33, 64, 1000, int.MaxValue];

    private static readonly char[] Delimiters = [',', ';', '\t', '|'];

    private static readonly int[] LongLengths =
        [28, 29, 30, 31, 32, 33, 34, 35, 36, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 95, 96, 97, 127, 128, 129, 200];

    public static TheoryData<int> Seeds
    {
        get
        {
            TheoryData<int> seeds = [];
            for (int seed = 1; seed <= 20; seed++)
            {
                seeds.Add(seed * 7919);
            }

            return seeds;
        }
    }

    // ----- The reference parser -----

    /// <summary>What a text holds, row by row, and the error that stops the reading, if any.</summary>
    private sealed class Expected
    {
        public List<string?[]> Rows { get; } = [];

        public List<long> Lines { get; } = [];

        public string[] Names { get; set; } = [];

        public int Columns { get; set; }

        /// <summary>The line the error names; 0 when the text is read to its end.</summary>
        public long ErrorLine { get; set; }

        public string ErrorKind { get; set; } = "";
    }

    /// <summary>
    /// The format, one character at a time: no buffer, no state machine, only
    /// the rules. Rows come first without any field count check, then the
    /// header and the field counts are applied to them.
    /// </summary>
    private static Expected Parse(string text, char delimiter, bool hasHeader)
    {
        List<string?[]> all = [];
        List<long> lines = [];
        long parseErrorLine = 0;
        string parseErrorKind = "";
        int i = 0;
        int n = text.Length;
        long line = 1;

        while (parseErrorLine == 0)
        {
            // Completely empty lines are skipped.
            while (i < n && (text[i] == '\n' || text[i] == '\r'))
            {
                if (text[i] == '\r' && i + 1 < n && text[i + 1] == '\n')
                {
                    i++;
                }

                i++;
                line++;
            }

            if (i >= n)
            {
                break;
            }

            long rowLine = line;
            List<string?> fields = [];

            while (true)
            {
                if (i >= n)
                {
                    // The text ends right after a delimiter: one more field, empty.
                    fields.Add(null);
                    break;
                }

                if (text[i] == '"')
                {
                    long quoteLine = line;
                    StringBuilder value = new();
                    int j = i + 1;
                    bool closed = false;

                    while (j < n)
                    {
                        char c = text[j];

                        if (c == '"')
                        {
                            if (j + 1 < n && text[j + 1] == '"')
                            {
                                value.Append('"');
                                j += 2;
                                continue;
                            }

                            j++;
                            closed = true;
                            break;
                        }

                        if (c == '\r')
                        {
                            value.Append('\r');
                            line++;
                            if (j + 1 < n && text[j + 1] == '\n')
                            {
                                value.Append('\n');
                                j++;
                            }

                            j++;
                            continue;
                        }

                        if (c == '\n')
                        {
                            line++;
                        }

                        value.Append(c);
                        j++;
                    }

                    if (!closed)
                    {
                        parseErrorLine = quoteLine;
                        parseErrorKind = "unclosed";
                        break;
                    }

                    fields.Add(value.ToString());
                    i = j;

                    if (i >= n)
                    {
                        break;
                    }

                    if (text[i] == delimiter)
                    {
                        i++;
                        continue;
                    }

                    if (text[i] == '\r' || text[i] == '\n')
                    {
                        if (text[i] == '\r' && i + 1 < n && text[i + 1] == '\n')
                        {
                            i++;
                        }

                        i++;
                        line++;
                        break;
                    }

                    parseErrorLine = line;
                    parseErrorKind = "after";
                    break;
                }

                int start = i;
                while (i < n && text[i] != delimiter && text[i] != '\r' && text[i] != '\n')
                {
                    i++;
                }

                fields.Add(i == start ? null : text[start..i]);

                if (i >= n)
                {
                    break;
                }

                if (text[i] == delimiter)
                {
                    i++;
                    continue;
                }

                if (text[i] == '\r' && i + 1 < n && text[i + 1] == '\n')
                {
                    i++;
                }

                i++;
                line++;
                break;
            }

            if (parseErrorLine == 0)
            {
                all.Add([.. fields]);
                lines.Add(rowLine);
            }
        }

        Expected result = new();
        int first = 0;

        if (hasHeader && all.Count > 0)
        {
            result.Names = [.. all[0].Select(name => name ?? "")];
            first = 1;
        }

        result.Columns = all.Count > 0 ? all[0].Length : 0;

        if (!hasHeader)
        {
            result.Names = [.. Enumerable.Range(1, result.Columns).Select(number => "Column" + number)];
        }

        for (int r = first; r < all.Count; r++)
        {
            if (all[r].Length != result.Columns)
            {
                result.ErrorLine = lines[r];
                result.ErrorKind = "count";
                return result;
            }

            result.Rows.Add(all[r]);
            result.Lines.Add(lines[r]);
        }

        result.ErrorLine = parseErrorLine;
        result.ErrorKind = parseErrorKind;
        return result;
    }

    // ----- What the reader gives -----

    private sealed class Seen
    {
        public List<string?[]> Rows { get; } = [];

        public List<long> Lines { get; } = [];

        public string[] Names { get; set; } = [];

        public int Columns { get; set; }

        public FormatException? Error { get; set; }
    }

    private static Seen Read(byte[] bytes, CsvOptions options, int chunk, Random order, bool peek)
    {
        Seen seen = new();

        try
        {
            using CsvReader reader = Csv.Read(new ChunkedStream(bytes, chunk), options);
            Names(reader, seen);

            if (peek)
            {
                _ = reader.HasRows;
            }

            while (reader.Read())
            {
                seen.Lines.Add(reader.Line);
                seen.Rows.Add(Fields(reader, order));
            }
        }
        catch (FormatException error)
        {
            seen.Error = error;
        }

        return seen;
    }

    private static async Task<Seen> ReadAsync(byte[] bytes, CsvOptions options, int chunk, Random order)
    {
        Seen seen = new();

        try
        {
            await using CsvReader reader = Csv.Read(new ChunkedStream(bytes, chunk), options);
            Names(reader, seen);

            while (await reader.ReadAsync())
            {
                seen.Lines.Add(reader.Line);
                seen.Rows.Add(Fields(reader, order));
            }
        }
        catch (FormatException error)
        {
            seen.Error = error;
        }

        return seen;
    }

    private static void Names(CsvReader reader, Seen seen)
    {
        seen.Columns = reader.FieldCount;
        seen.Names = new string[reader.FieldCount];
        for (int i = 0; i < seen.Names.Length; i++)
        {
            seen.Names[i] = reader.GetName(i);
        }
    }

    /// <summary>The fields of the current row, read in a random order.</summary>
    private static string?[] Fields(CsvReader reader, Random order)
    {
        string?[] row = new string?[reader.FieldCount];
        int[] ordinals = [.. Enumerable.Range(0, row.Length)];
        order.Shuffle(ordinals);

        foreach (int i in ordinals)
        {
            bool isNull = reader.IsDBNull(i);
            object value = reader.GetValue(i);
            Assert.Equal(isNull, value == DBNull.Value);

            if (isNull)
            {
                row[i] = null;
            }
            else
            {
                row[i] = reader.GetString(i);
                Assert.Equal(row[i], value);
            }
        }

        return row;
    }

    private static string Show(string text)
    {
        string cut = text.Length > 500 ? text[..500] + "..." : text;
        return "\"" + cut.Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal) + "\"";
    }

    private static string Row(string?[] row) => "[" + string.Join(" | ", row.Select(field => field is null ? "<null>" : Show(field))) + "]";

    /// <summary>Compares what the reader gave with what the reference says; the message names the case.</summary>
    private static void Compare(Expected expected, Seen seen, string text, string context)
    {
        string where = $"{context}, text {Show(text)}";

        int common = Math.Min(expected.Rows.Count, seen.Rows.Count);
        for (int r = 0; r < common; r++)
        {
            Assert.True(Enumerable.SequenceEqual(expected.Rows[r], seen.Rows[r]),
                $"Row {r}: expected {Row(expected.Rows[r])} but got {Row(seen.Rows[r])}; {where}");
            Assert.True(expected.Lines[r] == seen.Lines[r],
                $"Row {r}: expected line {expected.Lines[r]} but got {seen.Lines[r]}; {where}");
        }

        Assert.True(expected.Rows.Count == seen.Rows.Count,
            $"Expected {expected.Rows.Count} rows but got {seen.Rows.Count}"
            + $" (error expected: {expected.ErrorKind}@{expected.ErrorLine}; error got: {seen.Error?.Message}); {where}");

        if (expected.ErrorLine == 0)
        {
            Assert.True(seen.Error is null, $"Unexpected error {seen.Error?.Message}; {where}");
            Assert.True(Enumerable.SequenceEqual(expected.Names, seen.Names), $"Names differ; {where}");
        }
        else
        {
            Assert.True(seen.Error is not null, $"Expected a {expected.ErrorKind} error at line {expected.ErrorLine}; {where}");
            Match match = Regex.Match(seen.Error.Message, "(?i)line (\\d+)");
            Assert.True(match.Success && long.Parse(match.Groups[1].Value) == expected.ErrorLine,
                $"Expected the error to name line {expected.ErrorLine} ({expected.ErrorKind}) but got: {seen.Error.Message}; {where}");
        }
    }

    // ----- The generator -----

    private const string Letters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    private static string Word(Random random, int min, int max)
    {
        int length = random.Next(min, max + 1);
        return string.Create(length, random, static (span, rng) =>
        {
            for (int i = 0; i < span.Length; i++)
            {
                span[i] = Letters[rng.Next(Letters.Length)];
            }
        });
    }

    /// <summary>Text for a quoted field: letters with delimiters, quotes, line ends and non-ASCII characters among them.</summary>
    private static string Special(Random random, char delimiter, int length)
    {
        StringBuilder text = new(length);
        while (text.Length < length)
        {
            int pick = random.Next(100);
            if (pick < 66)
            {
                text.Append(Letters[random.Next(Letters.Length)]);
            }
            else if (pick < 74)
            {
                text.Append(delimiter);
            }
            else if (pick < 82)
            {
                text.Append('"');
            }
            else if (pick < 86)
            {
                text.Append('\r');
            }
            else if (pick < 90)
            {
                text.Append('\n');
            }
            else if (pick < 92)
            {
                text.Append("\r\n");
            }
            else if (pick < 95)
            {
                text.Append('é');
            }
            else if (pick < 98)
            {
                text.Append('日');
            }
            else
            {
                text.Append("😀");
            }
        }

        return text.ToString();
    }

    private static string Quoted(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static string Wide(Random random)
    {
        string[] pieces = ["é", "日", "😀", "ß", "Ω"];
        string piece = pieces[random.Next(pieces.Length)];
        return string.Concat(Enumerable.Repeat(piece, random.Next(1, 21)));
    }

    /// <summary>The text of one field, valid or not as the reference sees it.</summary>
    private static string Field(Random random, char delimiter)
    {
        switch (random.Next(15))
        {
            case 0:
            case 1:
                return "";
            case 2:
                return "\"\"";
            case 3:
            case 4:
                return Word(random, 1, 8);
            case 5:
                return random.Next(-100000, 100000).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + (random.Next(3) == 0 ? ".5" : "");
            case 6:
                int length = LongLengths[random.Next(LongLengths.Length)];
                return Word(random, length, length);
            case 7:
                string[] odd = ["ab\"cd", "a\"", "x\"\"y", "a\"b\"c", "abc\"", "é\"é"];
                return odd[random.Next(odd.Length)];
            case 8:
                return Quoted(Special(random, delimiter, random.Next(1, 12)));
            case 9:
                return Quoted(Special(random, delimiter, LongLengths[random.Next(LongLengths.Length)]));
            case 10:
                return Wide(random);
            case 11:
                return Quoted(Wide(random) + Special(random, delimiter, random.Next(0, 6)));
            case 12:
                string[] spaces = [" x ", " ", "  ", "a b"];
                return spaces[random.Next(spaces.Length)];
            case 13:
                string[] ends = ["\n", "\r\n", "\r", "\n\n", "a\r\nb", "\r\r\n"];
                return Quoted(ends[random.Next(ends.Length)]);
            default:
                return Quoted(Word(random, 1, 8));
        }
    }

    private static string LineEnd(int style) => style switch { 0 => "\n", 1 => "\r\n", _ => "\r" };

    /// <summary>A file with one column count throughout, a line end style per file, and a final line end or none.</summary>
    private static List<string[]> Rows(Random random, char delimiter, int columns, int count)
    {
        List<string[]> rows = [];
        for (int r = 0; r < count; r++)
        {
            string[] row = new string[columns];
            for (int c = 0; c < columns; c++)
            {
                row[c] = Field(random, delimiter);
            }

            rows.Add(row);
        }

        return rows;
    }

    private static string Join(Random random, List<string[]> rows, char delimiter, int style, bool finalEnd)
    {
        StringBuilder text = new();
        for (int r = 0; r < rows.Count; r++)
        {
            text.AppendJoin(delimiter, rows[r]);

            if (r < rows.Count - 1 || finalEnd)
            {
                text.Append(LineEnd(style));

                // Now and then a completely empty line.
                if (random.Next(30) == 0)
                {
                    text.Append(LineEnd(style));
                }
            }
        }

        return text.ToString();
    }

    private static void Check(int seed, int file, string text, char delimiter, bool hasHeader, int chunk, bool peek, bool asynchronous,
        string kind)
    {
        byte[] bytes = new UTF8Encoding(false).GetBytes(text);
        CsvOptions options = new() { Delimiter = delimiter, HasHeader = hasHeader };
        Expected expected = Parse(text, delimiter, hasHeader);
        string context = $"{kind} seed {seed} file {file} delimiter {Show(delimiter.ToString())} header {hasHeader} chunk {chunk} peek {peek}";

        Seen seen = asynchronous
            ? ReadAsync(bytes, options, chunk, new Random(file)).GetAwaiter().GetResult()
            : Read(bytes, options, chunk, new Random(file), peek);

        if (peek && expected.ErrorLine == 0 && !asynchronous)
        {
            // HasRows must agree with the reference as well.
            using CsvReader reader = Csv.Read(new ChunkedStream(bytes, chunk), options);
            Assert.True(reader.HasRows == expected.Rows.Count > 0, $"HasRows; {context}, text {Show(text)}");
        }

        Compare(expected, seen, text, (asynchronous ? "async " : "sync ") + context);
    }

    // ----- The tests -----

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ValidFilesAreReadAsTheReferenceReadsThem(int seed)
    {
        Random random = new(seed);

        for (int file = 0; file < FilesPerSeed; file++)
        {
            char delimiter = Delimiters[random.Next(Delimiters.Length)];
            int columns = random.Next(1, 13);
            List<string[]> rows = Rows(random, delimiter, columns, random.Next(0, 61));
            string text = Join(random, rows, delimiter, random.Next(3), random.Next(2) == 0);
            bool header = random.Next(2) == 0;
            int chunk = ChunkSizes[random.Next(ChunkSizes.Length)];

            Check(seed, file, text, delimiter, header, chunk, peek: random.Next(4) == 0, asynchronous: false, "valid");
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ValidFilesAreReadAsTheReferenceReadsThemAsynchronously(int seed)
    {
        Random random = new(seed + 1);

        for (int file = 0; file < FilesPerSeed; file++)
        {
            char delimiter = Delimiters[random.Next(Delimiters.Length)];
            int columns = random.Next(1, 13);
            List<string[]> rows = Rows(random, delimiter, columns, random.Next(0, 61));
            string text = Join(random, rows, delimiter, random.Next(3), random.Next(2) == 0);
            bool header = random.Next(2) == 0;
            int chunk = ChunkSizes[random.Next(ChunkSizes.Length)];

            Check(seed, file, text, delimiter, header, chunk, peek: false, asynchronous: true, "valid");
        }
    }

    /// <summary>A valid file with one row broken: an unclosed quote, text after a closing quote, a field too many or too few.</summary>
    private static string MalformedText(Random random, char delimiter)
    {
        int columns = random.Next(1, 8);
        List<string[]> rows = Rows(random, delimiter, columns, random.Next(1, 25));
        string[] victim = rows[random.Next(rows.Count)];
        int at = random.Next(victim.Length);

        switch (random.Next(5))
        {
            case 0:
                victim[at] = "\"" + Word(random, 0, 40) + (random.Next(2) == 0 ? "\n" + Word(random, 0, 5) : "");
                break;
            case 1:
                string[] after = ["\"abc\"x", "\"abc\" ", "\"\"x", "\"a\n\"z", "\"a\"\"b\"c"];
                victim[at] = after[random.Next(after.Length)];
                break;
            case 2:
                rows[rows.IndexOf(victim)] = [.. victim, Word(random, 1, 5)];
                break;
            case 3:
                rows[rows.IndexOf(victim)] = [.. victim.Take(Math.Max(0, victim.Length - 1))];
                break;
            default:
                victim[at] = "\"" + Word(random, 1, 40);
                break;
        }

        return Join(random, rows, delimiter, random.Next(3), random.Next(2) == 0);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void MalformedFilesFailAsTheReferenceSaysAndNameTheSameLine(int seed)
    {
        Random random = new(seed + 2);

        for (int file = 0; file < FilesPerSeed; file++)
        {
            char delimiter = Delimiters[random.Next(Delimiters.Length)];
            string text = MalformedText(random, delimiter);
            bool header = random.Next(2) == 0;
            int chunk = ChunkSizes[random.Next(ChunkSizes.Length)];
            bool asynchronous = random.Next(2) == 0;

            Check(seed, file, text, delimiter, header, chunk, peek: false, asynchronous, "malformed");
        }
    }

    [Fact]
    public void TheGeneratorsReachEveryKindOfErrorAndEveryChunkBorder()
    {
        Random random = new(99);
        Dictionary<string, int> kinds = [];

        for (int file = 0; file < 4000; file++)
        {
            char delimiter = Delimiters[random.Next(Delimiters.Length)];
            Expected expected = Parse(MalformedText(random, delimiter), delimiter, random.Next(2) == 0);
            kinds[expected.ErrorKind] = kinds.GetValueOrDefault(expected.ErrorKind) + 1;
        }

        Assert.True(kinds.GetValueOrDefault("unclosed") > 100, string.Join(", ", kinds));
        Assert.True(kinds.GetValueOrDefault("after") > 100, string.Join(", ", kinds));
        Assert.True(kinds.GetValueOrDefault("count") > 100, string.Join(", ", kinds));
        Assert.True(kinds.GetValueOrDefault("") > 100, string.Join(", ", kinds));

        // Fields of 28 to 36 bytes put a delimiter, a quote or a line end on each side of a 32-byte border.
        int longFields = 0;
        for (int i = 0; i < 2000; i++)
        {
            string field = Field(random, ',');
            longFields += Encoding.UTF8.GetByteCount(field) is >= 28 and <= 36 ? 1 : 0;
        }

        Assert.True(longFields > 100, longFields.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RandomSoupOfSpecialCharactersIsReadAsTheReferenceReadsIt(int seed)
    {
        Random random = new(seed + 3);
        string[] pieces = ["a", "b", ",", ",", "\"", "\"", "\"\"", "\r", "\n", "\r\n", " ", "é", ";", "xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx"];

        for (int file = 0; file < FilesPerSeed; file++)
        {
            StringBuilder text = new();
            int count = random.Next(0, 90);
            for (int i = 0; i < count; i++)
            {
                text.Append(pieces[random.Next(pieces.Length)]);
            }

            bool header = random.Next(2) == 0;
            int chunk = ChunkSizes[random.Next(ChunkSizes.Length)];

            Check(seed, file, text.ToString(), ',', header, chunk, peek: false, asynchronous: random.Next(2) == 0, "soup");
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void BigRowsMakeTheBufferGrowAndMove(int seed)
    {
        Random random = new(seed + 4);

        for (int file = 0; file < 4; file++)
        {
            char delimiter = Delimiters[random.Next(Delimiters.Length)];
            int columns = random.Next(2, 6);
            int rowCount = random.Next(20, 70);
            int huge = 0;
            StringBuilder text = new();
            string end = LineEnd(random.Next(3));
            List<string[]> rows = [];

            for (int r = 0; r < rowCount; r++)
            {
                string[] row = new string[columns];
                for (int c = 0; c < columns; c++)
                {
                    int kind = random.Next(20);

                    if (kind == 0 && huge < 2)
                    {
                        huge++;
                        int length = random.Next(100_000, 1_000_001);
                        row[c] = random.Next(2) == 0
                            ? Quoted(Special(random, delimiter, length))
                            : Word(random, length, length);
                    }
                    else if (kind < 6)
                    {
                        // A few KB: rows then straddle the point where the buffer is moved or grown.
                        row[c] = random.Next(2) == 0
                            ? Quoted(Special(random, delimiter, random.Next(500, 5000)))
                            : Word(random, 500, 5000);
                    }
                    else
                    {
                        row[c] = Field(random, delimiter);
                    }
                }

                rows.Add(row);
            }

            string joined = Join(random, rows, delimiter, 0, finalEnd: random.Next(2) == 0);
            text.Append(joined.Replace("\n", end, StringComparison.Ordinal));

            int[] chunks = [777, 4096, 65536, 100_000, 1 << 20, int.MaxValue];
            int chunk = chunks[random.Next(chunks.Length)];

            Check(seed, file, text.ToString(), delimiter, random.Next(2) == 0, chunk, peek: false, asynchronous: file % 2 == 0, "big");
        }
    }

    // ----- Streams -----

    /// <summary>A stream that gives at most <c>chunk</c> bytes a read; its asynchronous reads complete on another turn.</summary>
    private sealed class ChunkedStream(byte[] bytes, int chunk) : Stream
    {
        private int _position;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        private int Take(Span<byte> buffer)
        {
            int count = Math.Min(Math.Min(chunk, buffer.Length), bytes.Length - _position);
            bytes.AsSpan(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Take(buffer.AsSpan(offset, count));

#if !NETFRAMEWORK
        public override int Read(Span<byte> buffer) => Take(buffer);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            return Take(buffer.Span);
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
#else
        // .NET Framework streams have the array forms only.
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return Take(buffer.AsSpan(offset, count));
        }
#endif

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
