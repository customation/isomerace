namespace IsomerAce.UnitTests;

/// <summary>The example of docs/sources.md, "Sources read through a reader", as it is written there.</summary>
public sealed class ReaderSourceDocumentationTests
{
    public sealed class Ticket
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public string[]? Tags { get; set; }
    }

    // The reader: words separated by spaces, { } around an object, [ ] around a list. A ref struct, as
    // a reader over spans is; it is passed by reference and never boxed.
    public ref struct Words
    {
        private readonly string[] _words;
        private int _at;

        public Words(string text) => _words = text.Split(' ');

        public readonly string Current => _words[_at];

        public void Skip()
        {
            int depth = 0;

            do
            {
                depth += Current is "{" or "[" ? 1 : Current is "}" or "]" ? -1 : 0;

                if (depth > 0)
                {
                    _at++;
                }
            }
            while (depth > 0);
        }

        public int NextMember(Names names)
        {
            while (true)
            {
                _at++;

                if (Current == "}")
                {
                    return -1;
                }

                string key = Current;
                _at++;

                if (names.Find(key) is >= 0 and int place)
                {
                    return place;
                }

                Skip();
            }
        }

        public bool NextItem() => _words[++_at] != "]";

        public string? NextEntry() => _words[++_at] == "}" ? null : _words[_at++];
    }

    // What the lookup hands to NextMember: the names that are wanted, and where each is.
    public sealed class Names(IReadOnlyList<string> names)
    {
        private readonly List<string> _names = [.. names];

        public int Find(string name) => _names.IndexOf(name);
    }

    // The delegate types of the source: a read is generic, the others are not.
    public delegate T WordsRead<T>(ref Words reader);

    public delegate bool WordsIsNull(ref Words reader);

    public delegate void WordsSkip(ref Words reader);

    public delegate string? WordsBegin(ref Words reader);

    public delegate int WordsNextMember(ref Words reader, Names names, int previous);

    public delegate bool WordsNextItem(ref Words reader);

    public delegate string? WordsNextEntry(ref Words reader);

    public sealed class WordsSource : ReaderSource
    {
        public WordsSource()
            : base(typeof(WordsRead<>))
        {
            Value(new WordsRead<int>(static (ref Words reader) => int.Parse(reader.Current)));
            Value(new WordsRead<string>(static (ref Words reader) => reader.Current));
            Null(new WordsIsNull(static (ref Words reader) => reader.Current == "null"));
            Skip(new WordsSkip(static (ref Words reader) => reader.Skip()));

            Members(
                new WordsBegin(static (ref Words reader) => reader.Current == "{" ? null : $"An object is wanted, and this is '{reader.Current}'."),
                new WordsNextMember(static (ref Words reader, Names names, int previous) => reader.NextMember(names)));
            Items(
                new WordsBegin(static (ref Words reader) => reader.Current == "[" ? null : $"A list is wanted, and this is '{reader.Current}'."),
                new WordsNextItem(static (ref Words reader) => reader.NextItem()));
            Entries(
                new WordsBegin(static (ref Words reader) => reader.Current == "{" ? null : $"An object is wanted, and this is '{reader.Current}'."),
                new WordsNextEntry(static (ref Words reader) => reader.NextEntry()));
        }

        protected override object Lookup(IReadOnlyList<string> names) => new Names(names);
    }

    [Fact]
    public void The_example_reads_an_object_from_a_ref_struct_reader()
    {
        WordsSource source = new();
        WordsRead<Ticket> read = source.For<WordsRead<Ticket>>();

        Words words = new("{ Id 5 Extra { a [ 1 2 ] } Name Ann Tags [ x y ] }");
        Ticket ticket = read(ref words);

        Assert.Equal(5, ticket.Id);
        Assert.Equal("Ann", ticket.Name);
        Assert.Equal(["x", "y"], ticket.Tags!);
    }

    [Fact]
    public void The_example_reads_lists_and_dictionaries_and_says_what_it_refuses()
    {
        WordsSource source = new();

        Words list = new("[ 1 2 3 ]");
        Assert.Equal([1, 2, 3], source.For<WordsRead<List<int>>>()(ref list));

        Words entries = new("{ a 1 b 2 }");
        Assert.Equal(2, source.For<WordsRead<Dictionary<string, int>>>()(ref entries)["b"]);

        System.Data.DataException error = Assert.Throws<System.Data.DataException>(() =>
        {
            Words copy = new("7");
            source.For<WordsRead<Ticket>>()(ref copy);
        });
        Assert.Equal("Ticket could not be read: An object is wanted, and this is '7'.", error.Message);
    }
}
