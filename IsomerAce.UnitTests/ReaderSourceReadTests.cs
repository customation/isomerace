namespace IsomerAce.UnitTests;

public enum ReaderColor
{
    Red,
    Green,
}

public class ReaderLine
{
    public int Quantity { get; set; }

    public string? Product { get; set; }
}

public class ReaderCustomer
{
    public string? Name { get; set; }

    public int Id { get; set; }
}

public class ReaderOrder
{
    public int Id { get; set; }

    public string? Number { get; set; }

    public double Total { get; set; }

    public long Big { get; set; }

    public ReaderColor Color { get; set; }

    public int? Optional { get; set; }

    public ReaderCustomer? Customer { get; set; }

    public List<ReaderLine>? Lines { get; set; }

    public string[]? Tags { get; set; }
}

public record ReaderPoint(int X, int Y);

public record ReaderDefaults(int Id, string Name = "none", int Count = 7);

public class ReaderInit
{
    public int Id { get; init; }

    public string? Name { get; init; }
}

public struct ReaderStruct
{
    public int A { get; set; }

    public string? B { get; set; }
}

public class ReaderNode
{
    public int Value { get; set; }

    public ReaderNode? Next { get; set; }

    public List<ReaderNode>? Children { get; set; }
}

public class ReaderFirst
{
    public ReaderSecond? Second { get; set; }

    public int A { get; set; }
}

public class ReaderSecond
{
    public ReaderFirst? First { get; set; }

    public int B { get; set; }
}

public class ReaderGetOnly(int id, List<int>? numbers, Dictionary<string, int>? counts)
{
    public int Id { get; } = id;

    public List<int> Numbers { get; } = numbers ?? [];

    public Dictionary<string, int> Counts { get; } = counts ?? [];
}

public class ReaderAliased
{
    [SourceName("code")]
    public int Id { get; set; }

    [SourceName("title")]
    [SourceName("label")]
    public string? Name { get; set; }
}

/// <summary>A source of tokens read as the public API says: a ref struct reader, objects, lists, dictionaries.</summary>
public class ReaderSourceReadTests
{
    private static T Read<T>(string text) => Reading.Read<T>(text);

    [Fact]
    public void Scalars_are_read_at_the_root()
    {
        Assert.Equal(42, Read<int>("42"));
        Assert.Equal(-7L, Read<long>("-7"));
        Assert.Equal(1.5, Read<double>("1.5"));
        Assert.Equal("hi", Read<string>("\"hi\""));
        Assert.Equal(ReaderColor.Green, Read<ReaderColor>("\"Green\""));
    }

    [Fact]
    public void A_null_is_default_where_the_type_has_a_null()
    {
        Assert.Null(Read<string>("null"));
        Assert.Null(Read<int?>("null"));
        Assert.Null(Read<ReaderOrder>("null"));
        Assert.Null(Read<List<int>>("null"));
        Assert.Null(Read<int[]>("null"));
        Assert.Null(Read<Dictionary<string, int>>("null"));
    }

    [Fact]
    public void A_nullable_is_read_with_the_read_of_its_type()
    {
        Assert.Equal(5, Read<int?>("5"));
        Assert.Equal(ReaderColor.Red, Read<ReaderColor?>("\"Red\""));
    }

    [Fact]
    public void An_object_is_read_member_by_member()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Id": 3, "Number": "A-1", "Total": 2.5, "Big": 9000000000, "Color": "Green", "Optional": 4}""");

        Assert.Equal(3, order.Id);
        Assert.Equal("A-1", order.Number);
        Assert.Equal(2.5, order.Total);
        Assert.Equal(9000000000L, order.Big);
        Assert.Equal(ReaderColor.Green, order.Color);
        Assert.Equal(4, order.Optional);
        Assert.Null(order.Customer);
    }

    [Fact]
    public void The_order_the_members_arrive_in_does_not_matter()
    {
        ReaderOrder a = Read<ReaderOrder>("""{"Id": 1, "Number": "x", "Total": 2}""");
        ReaderOrder b = Read<ReaderOrder>("""{"Total": 2, "Number": "x", "Id": 1}""");

        Assert.Equal((a.Id, a.Number, a.Total), (b.Id, b.Number, b.Total));
        Assert.Equal((1, "x", 2.0), (b.Id, b.Number, b.Total));
    }

    [Fact]
    public void Members_that_are_not_wanted_are_passed_over_whatever_they_hold()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Extra": {"a": [1, {"b": 2}], "c": null}, "Id": 8, "More": [[1], []], "Number": "n", "Last": 5}""");

        Assert.Equal(8, order.Id);
        Assert.Equal("n", order.Number);
    }

    [Fact]
    public void A_member_that_is_missing_or_null_is_left_alone()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Id": 3, "Number": null, "Customer": null, "Lines": null, "Optional": null}""");

        Assert.Equal(3, order.Id);
        Assert.Null(order.Number);
        Assert.Null(order.Customer);
        Assert.Null(order.Lines);
        Assert.Null(order.Optional);
    }

    [Fact]
    public void A_null_is_a_missing_value_for_a_member_that_has_no_null()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Id": null, "Total": null}""");

        Assert.Equal(0, order.Id);
        Assert.Equal(0.0, order.Total);
    }

    [Fact]
    public void A_member_that_arrives_twice_is_read_again_and_the_last_wins()
    {
        Assert.Equal(2, Read<ReaderOrder>("""{"Id": 1, "Id": 2}""").Id);
    }

    [Fact]
    public void A_null_never_replaces_a_value_that_was_read()
    {
        Assert.Equal(1, Read<ReaderOrder>("""{"Id": 1, "Id": null}""").Id);
        Assert.Equal("a", Read<ReaderOrder>("""{"Number": "a", "Number": null}""").Number);
    }

    [Fact]
    public void A_nested_object_is_read_by_a_method_of_its_own()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Id": 1, "Customer": {"Name": "Ann", "Id": 9}, "Number": "z"}""");

        Assert.Equal("Ann", order.Customer!.Name);
        Assert.Equal(9, order.Customer.Id);
        Assert.Equal("z", order.Number);
    }

    [Fact]
    public void Lists_of_objects_and_of_text_are_read_from_their_items()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Lines": [{"Quantity": 2, "Product": "a"}, {"Product": "b"}, null], "Tags": ["x", "y"]}""");

        Assert.Equal(3, order.Lines!.Count);
        Assert.Equal(2, order.Lines[0].Quantity);
        Assert.Equal("b", order.Lines[1].Product);
        Assert.Null(order.Lines[2]);
        Assert.Equal(["x", "y"], order.Tags!);
    }

    [Fact]
    public void Every_kind_of_list_is_built_from_items()
    {
        Assert.Equal([1, 2, 3], Read<List<int>>("[1, 2, 3]"));
        Assert.Equal([1, 2, 3], Read<int[]>("[1, 2, 3]"));
        Assert.Equal([1, 2], Read<HashSet<int>>("[1, 2, 2]").Order());
        Assert.Equal([1, 2], Read<IList<int>>("[1, 2]"));
        Assert.Equal([1, 2], Read<ICollection<int>>("[1, 2]"));
        Assert.Equal([1, 2], Read<IReadOnlyList<int>>("[1, 2]"));
        Assert.Equal([1, 2], Read<IReadOnlyCollection<int>>("[1, 2]"));
        Assert.Equal([1, 2], Read<IEnumerable<int>>("[1, 2]"));
        Assert.Equal([1, 2], Read<ISet<int>>("[1, 2, 1]").Order());
#if NET
        Assert.Equal([1, 2], Read<IReadOnlySet<int>>("[1, 2, 1]").Order());
#endif
        Assert.Empty(Read<List<int>>("[]"));
        Assert.Empty(Read<int[]>("[]"));
    }

    [Fact]
    public void An_array_grows_past_its_first_size_and_is_cut_to_its_length()
    {
        int[] many = Read<int[]>("[" + string.Join(",", Enumerable.Range(0, 37)) + "]");

        Assert.Equal(Enumerable.Range(0, 37), many);
        Assert.Equal(37, many.Length);
        Assert.Equal(4, Read<int[]>("[1,2,3,4]").Length);
    }

    [Fact]
    public void Lists_of_lists_and_of_nullable_values_are_read()
    {
        Assert.Equal([[1], [2, 3], []], Read<List<List<int>>>("[[1], [2, 3], []]"));
        Assert.Equal([1, null, 3], Read<List<int?>>("[1, null, 3]"));
        Assert.Equal(["a", null], Read<List<string?>>("[\"a\", null]"));
        Assert.Equal([ReaderColor.Green, null], Read<ReaderColor?[]>("[\"Green\", null]"));
    }

    [Fact]
    public void Dictionaries_with_text_keys_are_read_from_entries_and_the_last_of_two_equal_keys_wins()
    {
        Dictionary<string, int> numbers = Read<Dictionary<string, int>>("""{"a": 1, "b": 2, "a": 3}""");

        Assert.Equal(2, numbers.Count);
        Assert.Equal(3, numbers["a"]);
        Assert.Equal(2, numbers["b"]);
        Assert.Equal(2, Read<IDictionary<string, int>>("""{"a": 1, "b": 2}""").Count);
        Assert.Equal(1, Read<IReadOnlyDictionary<string, int>>("""{"a": 1}""")["a"]);
        Assert.Empty(Read<Dictionary<string, int>>("{}"));
    }

    [Fact]
    public void Dictionary_values_can_be_objects_lists_and_null()
    {
        Dictionary<string, ReaderCustomer?> customers = Read<Dictionary<string, ReaderCustomer?>>("""{"x": {"Name": "Ann"}, "y": null}""");

        Assert.Equal("Ann", customers["x"]!.Name);
        Assert.Null(customers["y"]);
        Assert.Equal([1, 2], Read<Dictionary<string, int[]>>("""{"k": [1, 2]}""")["k"]);
        Assert.Null(Read<Dictionary<string, int?>>("""{"k": null}""")["k"]);
    }

    [Fact]
    public void A_collection_member_of_an_object_is_read_by_the_same_loops()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Lines": [], "Id": 4}""");

        Assert.Empty(order.Lines!);
        Assert.Equal(4, order.Id);
    }

    [Fact]
    public void A_record_is_built_through_its_constructor()
    {
        ReaderPoint point = Read<ReaderPoint>("""{"Y": 2, "X": 1}""");

        Assert.Equal(new ReaderPoint(1, 2), point);
    }

    [Fact]
    public void A_constructor_parameter_that_is_missing_gets_its_declared_default()
    {
        Assert.Equal(new ReaderDefaults(5, "none", 7), Read<ReaderDefaults>("""{"Id": 5}"""));
        Assert.Equal(new ReaderDefaults(5, "none", 7), Read<ReaderDefaults>("""{"Id": 5, "Name": null, "Count": null}"""));
        Assert.Equal(new ReaderDefaults(5, "n", 1), Read<ReaderDefaults>("""{"Count": 1, "Name": "n", "Id": 5}"""));
        Assert.Equal(new ReaderDefaults(0, "none", 7), Read<ReaderDefaults>("{}"));
    }

    [Fact]
    public void Init_only_members_are_set()
    {
        ReaderInit init = Read<ReaderInit>("""{"Name": "n", "Id": 3}""");

        Assert.Equal(3, init.Id);
        Assert.Equal("n", init.Name);
    }

    [Fact]
    public void A_struct_is_read_as_an_object_and_a_null_is_no_value_for_it()
    {
        ReaderStruct value = Read<ReaderStruct>("""{"B": "b", "A": 4}""");

        Assert.Equal(4, value.A);
        Assert.Equal("b", value.B);
        Assert.Null(Read<ReaderStruct?>("null"));
        Assert.Equal(1, Read<ReaderStruct?>("""{"A": 1}""")!.Value.A);
        Assert.Equal(2, Read<List<ReaderStruct>>("""[{"A": 1}, {"A": 2}]""")[1].A);
        Assert.Null(Read<List<ReaderStruct?>>("""[null]""")[0]);
    }

    [Fact]
    public void A_type_that_refers_to_itself_is_read_through_its_own_method()
    {
        ReaderNode node = Read<ReaderNode>("""{"Value": 1, "Next": {"Value": 2, "Next": {"Value": 3}}, "Children": [{"Value": 4, "Children": [{"Value": 5}]}]}""");

        Assert.Equal(1, node.Value);
        Assert.Equal(3, node.Next!.Next!.Value);
        Assert.Equal(5, node.Children![0].Children![0].Value);
        Assert.Equal(2, Read<List<ReaderNode>>("""[{"Value": 1}, {"Value": 2}]""")[1].Value);
    }

    [Fact]
    public void Two_types_that_hold_each_other_are_read_in_either_order_of_compiling()
    {
        const string text = """{"A": 1, "Second": {"B": 2, "First": {"A": 3, "Second": {"B": 4}}}}""";
        const string other = """{"B": 2, "First": {"A": 1, "Second": {"B": 5, "First": {"A": 6}}}}""";

        // A first, then B: each is compiled with the other inside it, then called on its own.
        TokenSource source = new();
        ReaderFirst first = Reading.Read<ReaderFirst>(source, text);

        Assert.Equal(1, first.A);
        Assert.Equal(2, first.Second!.B);
        Assert.Equal(3, first.Second.First!.A);
        Assert.Equal(4, first.Second.First.Second!.B);
        Assert.Equal(6, Reading.Read<ReaderSecond>(source, other).First!.Second!.First!.A);

        // B first, then A.
        TokenSource reversed = new();

        Assert.Equal(6, Reading.Read<ReaderSecond>(reversed, other).First!.Second!.First!.A);
        Assert.Equal(4, Reading.Read<ReaderFirst>(reversed, text).Second!.First!.Second!.B);
        Assert.Equal(2, Reading.Read<List<ReaderFirst>>(reversed, "[" + text + "]")[0].Second!.B);
    }

    [Fact]
    public void A_compile_that_fails_inside_a_type_it_holds_leaves_the_types_it_made_usable()
    {
        TokenSource source = new();

        // ReaderHoldsUnreadable holds a type the source cannot build, and ReaderFirst, which it can: the one that fails leaves the other right.
        Assert.False(source.TryFor<TokenRead<ReaderHoldsUnreadable>>(out _));
        Assert.Throws<InvalidOperationException>(() => source.For<TokenRead<ReaderHoldsUnreadable>>());
        Assert.Equal(7, Reading.Read<ReaderFirst>(source, """{"A": 7}""").A);
        Assert.False(source.TryFor<TokenRead<ReaderHoldsUnreadable>>(out _));
    }

    [Fact]
    public void A_member_that_a_constructor_parameter_feeds_is_left_out_by_includes_and_takes_its_default()
    {
        Hiding source = new(nameof(ReaderDefaults.Name));
        ReaderDefaults value = Reading.Read<ReaderDefaults>(source, """{"Id": 1, "Name": "x", "Count": 3}""");

        Assert.Equal(1, value.Id);
        Assert.Equal("none", value.Name);
        Assert.Equal(3, value.Count);
        Assert.DoesNotContain(source.Lookups, names => names.Contains("Name"));
    }

    [Fact]
    public void A_constructor_parameter_that_includes_leaves_out_and_that_has_no_default_cannot_be_filled()
    {
        Hiding source = new(nameof(ReaderPoint.X));

        Assert.False(source.TryFor<TokenRead<ReaderPoint>>(out _));
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => source.For<TokenRead<ReaderPoint>>());
        Assert.Contains("ReaderPoint", error.Message);
    }

    [Fact]
    public void A_member_without_a_setter_that_holds_a_collection_is_filled_through_the_constructor()
    {
        ReaderGetOnly value = Read<ReaderGetOnly>("""{"id": 1, "numbers": [1, 2, 3], "counts": {"a": 1, "b": 2}}""");

        Assert.Equal(1, value.Id);
        Assert.Equal([1, 2, 3], value.Numbers);
        Assert.Equal(2, value.Counts["b"]);
        Assert.Empty(Read<ReaderGetOnly>("""{"id": 2}""").Numbers);
        Assert.Empty(Read<ReaderGetOnly>("""{"numbers": null}""").Numbers);
        Assert.Equal([4], Read<List<ReaderGetOnly>>("""[{"numbers": [4]}]""")[0].Numbers);
    }

    [Fact]
    public void A_member_with_more_than_one_name_takes_the_best_name_in_either_arrival_order()
    {
        // Names are the aliases in order, then the member's own name.
        Assert.Equal(1, Read<ReaderAliased>("""{"code": 1, "Id": 2}""").Id);
        Assert.Equal(1, Read<ReaderAliased>("""{"Id": 2, "code": 1}""").Id);
        Assert.Equal(2, Read<ReaderAliased>("""{"Id": 2}""").Id);
        Assert.Equal("t", Read<ReaderAliased>("""{"Name": "n", "label": "l", "title": "t"}""").Name);
        Assert.Equal("t", Read<ReaderAliased>("""{"title": "t", "Name": "n", "label": "l"}""").Name);
        Assert.Equal("l", Read<ReaderAliased>("""{"Name": "n", "label": "l"}""").Name);
        Assert.Equal("t2", Read<ReaderAliased>("""{"title": "t", "title": "t2", "Name": "n"}""").Name);
    }

    [Fact]
    public void A_better_name_that_is_null_does_not_hide_a_worse_one()
    {
        Assert.Equal(2, Read<ReaderAliased>("""{"code": null, "Id": 2}""").Id);
    }

    [Fact]
    public void A_name_that_two_members_ask_for_is_read_once_and_given_to_both()
    {
        TwoNames source = new();
        TwoReaders target = Reading.Read<TwoReaders>(source, """{"x": 5}""");

        Assert.Equal(5, target.A);
        Assert.Equal(5, target.B);
        Assert.Single(source.Lookups, names => names.Length == 1 && names[0] == "x");
    }

    [Fact]
    public void A_name_that_two_members_ask_for_in_a_different_way_is_not_built()
    {
        TwoNames source = new();

        Assert.False(source.TryFor<TokenRead<TwoDifferent>>(out _));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(source.For<TokenRead<TwoDifferent>>);
        Assert.Contains("'x'", error.Message);
        Assert.Contains("TwoDifferent", error.Message);
    }

    [Fact]
    public void Only_the_members_the_plan_reads_have_a_name_in_the_lookup()
    {
        TokenSource source = new();
        _ = Reading.Read<ReaderCustomer>(source, """{"Name": "a"}""");

        Assert.Equal(["Name", "Id"], Assert.Single(source.Lookups));
    }

    [Fact]
    public void An_object_with_no_members_is_still_passed_over_to_its_last_token()
    {
        ReaderOrder order = Read<ReaderOrder>("""{"Customer": {}, "Id": 2}""");

        Assert.NotNull(order.Customer);
        Assert.Equal(2, order.Id);
        Assert.Equal(2, Read<ReaderOrder>("""{"Lines": [{}, {}], "Id": 2}""").Lines!.Count);
    }

    [Fact]
    public void The_methods_are_kept_and_the_same_for_a_target()
    {
        TokenSource source = new();

        Assert.Same(source.For<TokenRead<ReaderOrder>>(), source.For<TokenRead<ReaderOrder>>());
        Assert.Same(source.For<TokenRead<List<int>>>(), source.For<TokenRead<List<int>>>());
        Assert.Same(source.For<TokenRead<int>>(), source.For<TokenRead<int>>());
        Assert.True(source.TryFor(out TokenRead<ReaderLine>? line));
        Assert.Same(source.For<TokenRead<ReaderLine>>(), line);
    }

    [Fact]
    public void Many_threads_compile_and_read_at_once()
    {
        TokenSource source = new();
        const string text = """{"Id": 1, "Number": "n", "Customer": {"Name": "c", "Id": 2}, "Lines": [{"Quantity": 3, "Product": "p"}], "Tags": ["t"]}""";
        Exception? failure = null;

        Parallel.For(0, 64, _ =>
        {
            try
            {
                for (int round = 0; round < 20; round++)
                {
                    Tokens reader = new(text);
                    reader.Read();
                    ReaderOrder order = source.For<TokenRead<ReaderOrder>>()(ref reader);

                    Assert.Equal(1, order.Id);
                    Assert.Equal("c", order.Customer!.Name);
                    Assert.Equal(3, order.Lines![0].Quantity);

                    Tokens list = new("[1,2,3]");
                    list.Read();
                    Assert.Equal([1, 2, 3], source.For<TokenRead<List<int>>>()(ref list));
                }
            }
            catch (Exception error)
            {
                failure = error;
            }
        });

        Assert.Null(failure);
    }
}

public class TwoReaders
{
    [SourceName("x")]
    public int A { get; set; }

    [SourceName("x")]
    public int B { get; set; }
}

public class TwoDifferent
{
    [SourceName("x")]
    public int A { get; set; }

    [SourceName("x")]
    public long B { get; set; }
}

public class ReaderHoldsUnreadable
{
    public int Id { get; set; }

    public ReaderFirst? First { get; set; }

    public ReaderUnreadable? Other { get; set; }
}

public class ReaderUnreadable
{
    public Queue<int>? Queue { get; set; }
}

/// <summary>A source that leaves one member out.</summary>
internal sealed class Hiding(string hidden) : TokenSource
{
    protected override bool Includes(System.Reflection.MemberInfo member) => member.Name != hidden;
}

/// <summary>A source whose members ask for the names they are marked with, only.</summary>
internal sealed class TwoNames : TokenSource
{
    protected override IReadOnlyList<string> NamesOf(System.Reflection.MemberInfo member, IReadOnlyList<string> names) => [names[0]];
}
