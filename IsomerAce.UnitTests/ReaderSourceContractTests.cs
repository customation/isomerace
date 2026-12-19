using System.Reflection;

namespace IsomerAce.UnitTests;

internal delegate T CursorRead<T>(ref TokenCursor reader);

internal delegate T StructRead<T>(ref StructCursor reader);

/// <summary>A reader that is a struct, passed by reference as any other.</summary>
internal struct StructCursor(string[] tokens)
{
    public string[] Tokens = tokens;

    public int Position;
}

/// <summary>The calls of a flat token format ("{", "Id", "5", "}"), written once over a token array and a position.</summary>
internal static class FlatReads
{
    public static bool IsNull(string[] tokens, ref int at) => tokens[at] == "null";

    public static void Skip(string[] tokens, ref int at)
    {
        int depth = 0;

        do
        {
            depth += tokens[at] is "{" or "[" ? 1 : tokens[at] is "}" or "]" ? -1 : 0;

            if (depth > 0)
            {
                at++;
            }
        }
        while (depth > 0);
    }

    public static string? BeginObject(string[] tokens, ref int at) => tokens[at] == "{" ? null : $"An object is wanted, and this is '{tokens[at]}'.";

    public static string? BeginList(string[] tokens, ref int at) => tokens[at] == "[" ? null : $"A list is wanted, and this is '{tokens[at]}'.";

    public static int NextMember(string[] tokens, ref int at, TokenNames names)
    {
        while (true)
        {
            at++;

            if (tokens[at] == "}")
            {
                return -1;
            }

            string key = tokens[at++];

            if (names.Find(key) is int place and >= 0)
            {
                return place;
            }

            Skip(tokens, ref at);
        }
    }

    public static bool NextItem(string[] tokens, ref int at) => tokens[++at] != "]";

    public static string? NextEntry(string[] tokens, ref int at)
    {
        if (tokens[++at] == "}")
        {
            return null;
        }

        return tokens[at++];
    }
}

internal delegate bool CursorIsNull(ref TokenCursor reader);

internal delegate void CursorSkip(ref TokenCursor reader);

internal delegate string? CursorBegin(ref TokenCursor reader);

internal delegate int CursorNextMember(ref TokenCursor reader, TokenNames names, int previous);

internal delegate bool CursorNextItem(ref TokenCursor reader);

internal delegate string? CursorNextEntry(ref TokenCursor reader);

/// <summary>A source whose reader is a class.</summary>
internal sealed class CursorSource : ReaderSource
{
    private readonly string[] _tokens;

    public CursorSource(string[] tokens)
        : base(typeof(CursorRead<>))
    {
        _tokens = tokens;
        Value(new CursorRead<int>((ref TokenCursor c) => int.Parse(c.Current, System.Globalization.CultureInfo.InvariantCulture)));
        Value(new CursorRead<string>(static (ref TokenCursor c) => c.Current));
        Null(new CursorIsNull((ref TokenCursor c) => c.Current == "null"));
        Skip(new CursorSkip(static (ref TokenCursor c) => c.Skip()));
        Members(new CursorBegin(static (ref TokenCursor c) => c.Current == "{" ? null : "An object is wanted."), new CursorNextMember(static (ref TokenCursor c, TokenNames names, int previous) => c.NextMember(names)));
        Items(new CursorBegin(static (ref TokenCursor c) => c.Current == "[" ? null : "A list is wanted."), new CursorNextItem(static (ref TokenCursor c) => c.NextItem()));
        Entries(new CursorBegin(static (ref TokenCursor c) => c.Current == "{" ? null : "An object is wanted."), new CursorNextEntry(static (ref TokenCursor c) => c.NextEntry()));
    }

    protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);

    public T Read<T>()
    {
        TokenCursor cursor = new(_tokens);
        return For<CursorRead<T>>()(ref cursor);
    }
}

/// <summary>A source whose reader is a struct.</summary>
internal sealed class StructSource : ReaderSource
{
    public StructSource()
        : base(typeof(StructRead<>))
    {
        Value(new StructRead<int>(static (ref StructCursor c) => int.Parse(c.Tokens[c.Position], System.Globalization.CultureInfo.InvariantCulture)));
        Value(new StructRead<string>(static (ref StructCursor c) => c.Tokens[c.Position]));
        Null(new StructIsNull(static (ref StructCursor c) => FlatReads.IsNull(c.Tokens, ref c.Position)));
        Skip(new StructSkip(static (ref StructCursor c) => FlatReads.Skip(c.Tokens, ref c.Position)));
        Members(
            new StructBegin(static (ref StructCursor c) => FlatReads.BeginObject(c.Tokens, ref c.Position)),
            new StructNextMember(static (ref StructCursor c, TokenNames names, int previous) => FlatReads.NextMember(c.Tokens, ref c.Position, names)));
        Items(
            new StructBegin(static (ref StructCursor c) => FlatReads.BeginList(c.Tokens, ref c.Position)),
            new StructNextItem(static (ref StructCursor c) => FlatReads.NextItem(c.Tokens, ref c.Position)));
        Entries(
            new StructBegin(static (ref StructCursor c) => FlatReads.BeginObject(c.Tokens, ref c.Position)),
            new StructNextEntry(static (ref StructCursor c) => FlatReads.NextEntry(c.Tokens, ref c.Position)));
    }

    protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);

    public T Read<T>(string[] tokens)
    {
        StructCursor cursor = new(tokens);
        return For<StructRead<T>>()(ref cursor);
    }
}

internal delegate bool StructIsNull(ref StructCursor reader);

internal delegate void StructSkip(ref StructCursor reader);

internal delegate string? StructBegin(ref StructCursor reader);

internal delegate int StructNextMember(ref StructCursor reader, TokenNames names, int previous);

internal delegate bool StructNextItem(ref StructCursor reader);

internal delegate string? StructNextEntry(ref StructCursor reader);

/// <summary>A source that notes what the engine calls, to see where the reader stands at each call.</summary>
internal sealed class RecordingSource : ReaderSource
{
    public List<int> Previous { get; } = [];

    public List<TokenKind> Nulls { get; } = [];

    public List<TokenKind> Skips { get; } = [];

    public List<(string Call, TokenKind Kind)> Begins { get; } = [];

    public RecordingSource()
        : base(typeof(TokenRead<>))
    {
        Value(new TokenRead<int>(TokenReads.Int));
        Value(new TokenRead<string>(TokenReads.Text));
        Null(new TokenIsNull(CheckNull));
        Skip(new TokenSkip(SkipValue));
        Members(new TokenBegin(BeginMembers), new TokenNextMember(NextMember));
        Items(new TokenBegin(BeginItems), new TokenNextItem(TokenReads.NextItem));
        Entries(new TokenBegin(BeginEntries), new TokenNextEntry(TokenReads.NextEntry));
    }

    private bool CheckNull(ref Tokens reader)
    {
        Nulls.Add(reader.Kind);
        return reader.Kind == TokenKind.Null;
    }

    private void SkipValue(ref Tokens reader)
    {
        Skips.Add(reader.Kind);
        reader.Skip();
    }

    private string? BeginMembers(ref Tokens reader)
    {
        Begins.Add(("Members", reader.Kind));
        return TokenReads.BeginObject(ref reader);
    }

    private string? BeginItems(ref Tokens reader)
    {
        Begins.Add(("Items", reader.Kind));
        return TokenReads.BeginList(ref reader);
    }

    private string? BeginEntries(ref Tokens reader)
    {
        Begins.Add(("Entries", reader.Kind));
        return TokenReads.BeginObject(ref reader);
    }

    private int NextMember(ref Tokens reader, TokenNames names, int previous)
    {
        Previous.Add(previous);
        return TokenReads.NextMember(ref reader, names, previous);
    }

    protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);

    public T Read<T>(string text)
    {
        Tokens reader = new(text);
        reader.Read();
        return For<TokenRead<T>>()(ref reader);
    }
}

/// <summary>The registrations and the rules of where the reader stands, as the public API documents them.</summary>
public class ReaderSmall
{
    public int Id { get; set; }

    public string? Number { get; set; }

    public ReaderCustomer? Customer { get; set; }

    public List<ReaderLine>? Lines { get; set; }

    public string[]? Tags { get; set; }
}

public class ReaderSourceContractTests
{
    private static string[] Flat(string text) => text.Split(' ');

    [Fact]
    public void A_reader_that_is_a_class_reads_objects_lists_and_dictionaries()
    {
        Assert.Equal(5, new CursorSource(Flat("5")).Read<int>());

        ReaderSmall order = new CursorSource(Flat("{ Id 5 Skipped { a [ 1 2 ] } Number abc Lines [ { Quantity 2 Product p } { Quantity 3 } ] Customer null }")).Read<ReaderSmall>();

        Assert.Equal(5, order.Id);
        Assert.Equal("abc", order.Number);
        Assert.Equal([2, 3], order.Lines!.Select(line => line.Quantity));
        Assert.Equal("p", order.Lines![0].Product);
        Assert.Null(order.Customer);

        Dictionary<string, int[]> dictionary = new CursorSource(Flat("{ a [ 1 2 ] b [ ] }")).Read<Dictionary<string, int[]>>();

        Assert.Equal([1, 2], dictionary["a"]);
        Assert.Empty(dictionary["b"]);
        Assert.Null(new CursorSource(Flat("null")).Read<List<int>>());
    }

    [Fact]
    public void A_reader_that_is_a_struct_is_passed_on_by_reference_and_keeps_its_place()
    {
        StructSource source = new();

        ReaderSmall order = source.Read<ReaderSmall>(Flat("{ Number n Customer { Name c Id 4 } Id 1 Tags [ a b ] }"));

        Assert.Equal(1, order.Id);
        Assert.Equal("n", order.Number);
        Assert.Equal(4, order.Customer!.Id);
        Assert.Equal(["a", "b"], order.Tags!);
        Assert.Equal(7, source.Read<int>(Flat("7")));
    }

    [Fact]
    public void The_reader_of_each_kind_reports_failures_as_the_source_does()
    {
        System.Data.DataException error = Assert.Throws<System.Data.DataException>(
            () => new CursorSource(Flat("{ Id x }")).Read<ReaderSmall>());

        Assert.StartsWith("Property 'Id' could not be read into ReaderSmall.Id (Int32): ", error.Message);

        error = Assert.Throws<System.Data.DataException>(() => new CursorSource(Flat("{ Customer 5 }")).Read<ReaderSmall>());
        Assert.Equal("Property 'Customer' could not be read into ReaderSmall.Customer (ReaderCustomer): An object is wanted.", error.Message);
    }

    [Fact]
    public void Previous_is_minus_one_first_and_what_next_returned_last_for_this_object()
    {
        RecordingSource source = new();

        _ = source.Read<ReaderLine>("""{"Product": "p", "Other": [1], "Quantity": 2}""");

        // The names are asked for in the order of the plan: Quantity (a member) before Product; "Other" is not one.
        Assert.Equal([-1, 1, 0], source.Previous);

        source.Previous.Clear();
        _ = source.Read<ReaderSmall>("""{"Customer": {"Id": 1, "Name": "a"}, "Id": 2}""");

        // The nested object's own loop starts again at -1.
        Assert.Equal(-1, source.Previous[0]);
        Assert.Contains(-1, source.Previous.Skip(1));
    }

    [Fact]
    public void Begin_null_skip_and_a_value_read_are_called_with_the_reader_on_the_first_token_of_a_value()
    {
        RecordingSource source = new();

        _ = source.Read<ReaderAliased>("""{"code": 1, "Id": 2, "Name": "n", "gap": {"x": [1]}}""");

        Assert.Equal([("Members", TokenKind.OpenObject)], source.Begins);
        Assert.Equal([TokenKind.OpenObject, TokenKind.Number, TokenKind.Number, TokenKind.Text], source.Nulls);

        // "Id" arrives after "code", its better name: it is passed over, from its first token.
        Assert.Equal([TokenKind.Number], source.Skips.Take(1));
    }

    [Fact]
    public void A_value_that_is_read_or_skipped_leaves_the_reader_on_its_last_token()
    {
        // A list of objects: if the object before it left the reader past its last token, the next element would be lost.
        RecordingSource source = new();

        ReaderLine[] lines = source.Read<ReaderLine[]>("""[{"Quantity": 1, "Skipped": {"a": [1, 2]}}, {"Quantity": 2}, {}]""");

        Assert.Equal([1, 2, 0], lines.Select(line => line.Quantity));

        List<ReaderSmall> orders = source.Read<List<ReaderSmall>>("""[{"Lines": [{"Quantity": 1}], "Id": 1}, {"Id": 2}]""");

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal(1, orders[0].Lines![0].Quantity);
    }

    [Fact]
    public void The_constructor_refuses_a_type_that_is_not_the_shape_of_a_read()
    {
        Assert.Throws<ArgumentNullException>(() => new Probe(null!));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(int)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(Func<int>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(TokenIsNull)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(Func<,>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(NotByRef<>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(InRead<>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(OutRead<>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(ReadonlyRead<>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(WrongReturn<>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(TwoParameters<>)));
        Assert.Throws<ArgumentException>(() => new Probe(typeof(TwoTypeParameters<,>)));
        _ = new Probe(typeof(TokenRead<>));
        _ = new Probe(typeof(CursorRead<>));
    }

    [Fact]
    public void Each_registration_checks_its_shape_and_says_what_was_wanted_and_what_was_given()
    {
        Probe probe = new(typeof(TokenRead<>));

        ArgumentException read = Assert.Throws<ArgumentException>(() => probe.AddValue(new Func<int>(() => 1)));
        Assert.Contains("TokenRead<T>", read.Message);
        Assert.Contains("Func<Int32>", read.Message);
        Assert.Throws<ArgumentException>(() => probe.AddValue(new CursorRead<int>(static (ref TokenCursor _) => 1)));
        Assert.Throws<ArgumentNullException>(() => probe.AddValue((Delegate)null!));
        Assert.Throws<ArgumentNullException>(() => probe.AddOpen(null!));

        ArgumentException isNull = Assert.Throws<ArgumentException>(() => probe.AddNull(new TokenSkip(TokenReads.Skip)));
        Assert.Contains("bool (ref Tokens)", isNull.Message);
        Assert.Contains("TokenSkip", isNull.Message);
        Assert.Throws<ArgumentException>(() => probe.AddNull(new CursorIsNull(static (ref TokenCursor _) => true)));
        Assert.Throws<ArgumentException>(() => probe.AddSkip(new TokenIsNull(TokenReads.IsNull)));

        // in, out and ref readonly have the type of ref and say something else about the reader.
        Assert.Throws<ArgumentException>(() => probe.AddNull(new InIsNull(static (in Tokens _) => true)));
        Assert.Throws<ArgumentException>(() => probe.AddNull(new OutIsNull(static (out Tokens reader) => { reader = default; return true; })));
        Assert.Throws<ArgumentException>(() => probe.AddSkip(new ReadonlySkip(static (ref readonly Tokens _) => { })));

        Assert.Throws<ArgumentException>(() => probe.AddMembers(new TokenBegin(TokenReads.BeginObject), new TokenNextItem(TokenReads.NextItem)));
        Assert.Throws<ArgumentException>(() => probe.AddMembers(new TokenIsNull(TokenReads.IsNull), new TokenNextMember(TokenReads.NextMember)));
        Assert.Throws<ArgumentException>(() => probe.AddMembers(new TokenBegin(TokenReads.BeginObject), new BadNames(static (ref Tokens _, int __, int ___) => 0)));
        Assert.Throws<ArgumentException>(() => probe.AddMembers(new TokenBegin(TokenReads.BeginObject), new ValueNames(static (ref Tokens _, Guid __, int ___) => 0)));
        Assert.Throws<ArgumentException>(() => probe.AddItems(new TokenBegin(TokenReads.BeginList), new TokenNextEntry(TokenReads.NextEntry)));
        Assert.Throws<ArgumentException>(() => probe.AddEntries(new TokenBegin(TokenReads.BeginObject), new TokenNextItem(TokenReads.NextItem)));
        Assert.Throws<ArgumentNullException>(() => probe.AddEntries(null!, new TokenNextEntry(TokenReads.NextEntry)));
    }

    [Fact]
    public void Registrations_that_are_made_twice_are_refused()
    {
        Probe probe = new(typeof(TokenRead<>));

        probe.AddValue(new TokenRead<int>(TokenReads.Int));
        Assert.Throws<ArgumentException>(() => probe.AddValue(new TokenRead<int>(TokenReads.Int)));

        probe.AddNull(new TokenIsNull(TokenReads.IsNull));
        Assert.Throws<InvalidOperationException>(() => probe.AddNull(new TokenIsNull(TokenReads.IsNull)));

        probe.AddSkip(new TokenSkip(TokenReads.Skip));
        Assert.Throws<InvalidOperationException>(() => probe.AddSkip(new TokenSkip(TokenReads.Skip)));

        probe.AddMembers(new TokenBegin(TokenReads.BeginObject), new TokenNextMember(TokenReads.NextMember));
        Assert.Throws<InvalidOperationException>(() => probe.AddMembers(new TokenBegin(TokenReads.BeginObject), new TokenNextMember(TokenReads.NextMember)));

        probe.AddItems(new TokenBegin(TokenReads.BeginList), new TokenNextItem(TokenReads.NextItem));
        Assert.Throws<InvalidOperationException>(() => probe.AddItems(new TokenBegin(TokenReads.BeginList), new TokenNextItem(TokenReads.NextItem)));

        probe.AddEntries(new TokenBegin(TokenReads.BeginObject), new TokenNextEntry(TokenReads.NextEntry));
        Assert.Throws<InvalidOperationException>(() => probe.AddEntries(new TokenBegin(TokenReads.BeginObject), new TokenNextEntry(TokenReads.NextEntry)));
    }

    [Fact]
    public void A_registered_source_reads_through_every_kind_of_delegate_the_engine_can_call()
    {
        // A static method, an instance method of an object, a static lambda and a closure over a local are all called.
        int calls = 0;
        Mixed source = new(() => calls++);

        Tokens reader = new("""{"Id": 3, "Name": "x"}""");
        reader.Read();
        ReaderCustomer value = source.For<TokenRead<ReaderCustomer>>()(ref reader);

        Assert.Equal(3, value.Id);
        Assert.Equal("x", value.Name);
        Assert.True(calls > 0);
    }

    [Fact]
    public void The_description_is_the_sources_to_set()
    {
        Assert.Equal("the tokens", new TokenSource().Description);
        Assert.Contains("Tokens", new Probe(typeof(TokenRead<>)).Description);
    }

    private delegate int BadNames(ref Tokens reader, int names, int previous);

    private delegate int ValueNames(ref Tokens reader, Guid names, int previous);

    private delegate T NotByRef<T>(Tokens reader);

    private delegate T InRead<T>(in Tokens reader);

    private delegate T OutRead<T>(out Tokens reader);

    private delegate T ReadonlyRead<T>(ref readonly Tokens reader);

    private delegate bool InIsNull(in Tokens reader);

    private delegate bool OutIsNull(out Tokens reader);

    private delegate void ReadonlySkip(ref readonly Tokens reader);

    private delegate int WrongReturn<T>(ref Tokens reader);

    private delegate T TwoParameters<T>(ref Tokens reader, int more);

    private delegate T TwoTypeParameters<T, TOther>(ref Tokens reader);

    /// <summary>Opens the registrations to the tests.</summary>
    private sealed class Probe(Type read) : ReaderSource(read)
    {
        public void AddValue(Delegate value) => Value(value);

        public void AddOpen(Func<Type, Delegate?> open) => Value(open);

        public void AddNull(Delegate isNull) => Null(isNull);

        public void AddSkip(Delegate skip) => Skip(skip);

        public void AddMembers(Delegate begin, Delegate next) => Members(begin, next);

        public void AddItems(Delegate begin, Delegate next) => Items(begin, next);

        public void AddEntries(Delegate begin, Delegate next) => Entries(begin, next);

        protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);
    }

    /// <summary>Registers each call as a different kind of delegate.</summary>
    private sealed class Mixed : ReaderSource
    {
        private readonly Action _count;

        public Mixed(Action count)
            : base(typeof(TokenRead<>))
        {
            _count = count;
            Value(new TokenRead<int>(TokenReads.Int));
            Value(new TokenRead<string>(Text));
            Null(new TokenIsNull((ref Tokens reader) =>
            {
                count();
                return reader.Kind == TokenKind.Null;
            }));
            Skip(new TokenSkip(TokenReads.Skip));
            Members(new TokenBegin(TokenReads.BeginObject), new TokenNextMember(static (ref Tokens reader, TokenNames names, int previous) => TokenReads.NextMember(ref reader, names, previous)));
        }

        private string Text(ref Tokens reader)
        {
            _count();
            return TokenReads.Text(ref reader);
        }

        protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);
    }
}
