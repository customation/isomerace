using System.Data;

namespace IsomerAce.UnitTests;

public class ReaderOrderWrapper
{
    public ReaderOrder? Order { get; set; }

    public List<ReaderOrder>? Orders { get; set; }

    public Dictionary<string, ReaderCustomer>? Customers { get; set; }
}

public class ReaderHidden
{
    public int Id { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Secret { get; set; }

    public string? Name { get; set; }
}

public class ReaderNoRead
{
    public Guid Key { get; set; }
}

public abstract class ReaderAbstract
{
    public int Id { get; set; }
}

public class ReaderWithKeyless
{
    public Dictionary<int, string>? ByNumber { get; set; }
}

/// <summary>What a failure says, where it was met, and what a source that cannot read a target says.</summary>
public class ReaderSourceFailureTests
{
    private static T Read<T>(string text) => Reading.Read<T>(text);

    private static DataException Fails<T>(string text) => Assert.Throws<DataException>(() => Read<T>(text));

    [Fact]
    public void A_member_that_cannot_be_read_names_the_member_the_value_and_the_reason()
    {
        DataException error = Fails<ReaderOrder>("""{"Id": "x"}""");

        Assert.Equal("Property 'Id' could not be read into ReaderOrder.Id (Int32): A number is wanted, and this is a text.", error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void A_constructor_parameter_that_cannot_be_read_says_so()
    {
        DataException error = Fails<ReaderPoint>("""{"X": 1, "Y": "q"}""");

        Assert.Equal("Property 'Y' could not be read into parameter 'Y' of ReaderPoint: A number is wanted, and this is a text.", error.Message);
    }

    [Fact]
    public void A_failure_in_a_nested_object_is_reported_once_by_the_member_it_is_in()
    {
        DataException error = Fails<ReaderOrder>("""{"Customer": {"Name": "a", "Id": "bad"}}""");

        Assert.Equal("Property 'Id' could not be read into ReaderCustomer.Id (Int32): A number is wanted, and this is a text.", error.Message);
    }

    [Fact]
    public void A_nested_value_that_is_not_an_object_is_refused_for_the_member()
    {
        DataException error = Fails<ReaderOrder>("""{"Customer": 5}""");

        Assert.Equal("Property 'Customer' could not be read into ReaderOrder.Customer (ReaderCustomer): An object is wanted, and this is a number.", error.Message);
    }

    [Fact]
    public void A_value_that_is_not_an_object_is_refused_at_the_root_as_the_type_that_could_not_be_read()
    {
        DataException error = Fails<ReaderOrder>("[1]");

        Assert.Equal("ReaderOrder could not be read: An object is wanted, and this is a list.", error.Message);
        Assert.Equal("ReaderCustomer could not be read: An object is wanted, and this is a text.", Fails<ReaderCustomer>("\"a\"").Message);
    }

    [Fact]
    public void An_element_that_cannot_be_read_is_named_by_its_place()
    {
        DataException error = Fails<ReaderOrder>("""{"Tags": ["a", 2, "c"]}""");

        Assert.Equal(
            "Property 'Tags' could not be read into ReaderOrder.Tags (String[]): The element at index 1 could not be read as String: A text is wanted, and this is a number.",
            error.Message);
    }

    [Fact]
    public void A_null_element_of_a_type_without_a_null_fails_as_any_other_value_that_cannot_be_read()
    {
        DataException error = Fails<List<int>>("[1, null]");

        Assert.Equal("List<Int32> could not be read: The element at index 1 could not be read as Int32: A number is wanted, and this is a null.", error.Message);
    }

    [Fact]
    public void An_element_that_is_an_object_reports_its_own_member_and_the_list_passes_it_on()
    {
        DataException error = Fails<ReaderOrder>("""{"Lines": [{"Quantity": 1}, {"Quantity": "q"}]}""");

        Assert.Equal("Property 'Quantity' could not be read into ReaderLine.Quantity (Int32): A number is wanted, and this is a text.", error.Message);
    }

    [Fact]
    public void An_element_that_is_not_an_object_is_refused_and_named_by_its_place()
    {
        DataException error = Fails<ReaderOrder>("""{"Lines": [{"Quantity": 1}, 7]}""");

        Assert.Equal(
            "Property 'Lines' could not be read into ReaderOrder.Lines (List`1): The element at index 1 could not be read as ReaderLine: An object is wanted, and this is a number.",
            error.Message);
    }

    [Fact]
    public void A_value_that_is_not_a_list_is_refused_for_the_member_and_for_the_root()
    {
        Assert.Equal(
            "Property 'Lines' could not be read into ReaderOrder.Lines (List`1): A list is wanted, and this is an object.",
            Fails<ReaderOrder>("""{"Lines": {}}""").Message);
        Assert.Equal("List<Int32> could not be read: A list is wanted, and this is a number.", Fails<List<int>>("4").Message);
    }

    [Fact]
    public void An_entry_that_cannot_be_read_is_named_by_its_key()
    {
        DataException error = Fails<Dictionary<string, int>>("""{"a": 1, "b": "x"}""");

        Assert.Equal("Dictionary<String, Int32> could not be read: The entry 'b' could not be read as Int32: A number is wanted, and this is a text.", error.Message);

        DataException member = Fails<ReaderOrderWrapper>("""{"Customers": {"a": {"Name": "n"}, "b": 5}}""");

        Assert.Equal(
            "Property 'Customers' could not be read into ReaderOrderWrapper.Customers (Dictionary`2): The entry 'b' could not be read as ReaderCustomer: An object is wanted, and this is a number.",
            member.Message);
    }

    [Fact]
    public void A_failure_of_the_reader_itself_is_named_by_the_place_it_met_it()
    {
        DataException list = Fails<List<int>>("[1, 2");
        Assert.Equal("List<Int32> could not be read: The element at index 2 could not be read as Int32: The text ends inside a list.", list.Message);

        DataException order = Fails<ReaderOrder>("""{"Id": 1, @""");
        Assert.Equal("ReaderOrder could not be read: Unexpected '@'.", order.Message);
        Assert.IsType<FormatException>(order.InnerException);
    }

    [Fact]
    public void A_scalar_that_cannot_be_read_at_the_root_is_reported_for_the_value()
    {
        DataException error = Fails<int>("\"x\"");

        Assert.Equal("The value could not be read into Int32: A number is wanted, and this is a text.", error.Message);
        Assert.Equal("The value could not be read into Int32: A number is wanted, and this is a null.", Fails<int>("null").Message);
    }

    [Fact]
    public void Failed_describe_names_includes_and_names_of_are_the_sources_to_override()
    {
        Renaming source = new();
        ReaderHidden value = Reading.Read<ReaderHidden>(source, """{"id": 3, "SECRET": "s", "name": "n"}""");

        Assert.Equal(3, value.Id);
        Assert.Null(value.Secret);
        Assert.Equal("n", value.Name);
        Assert.Equal(["id", "name"], Assert.Single(source.Lookups));

        Reported error = Assert.Throws<Reported>(() => Reading.Read<ReaderHidden>(source, """{"id": "bad"}"""));
        Assert.Equal("<id> could not be read into ReaderHidden.Id (Int32)", error.Message);
        Assert.IsType<FormatException>(error.InnerException);
    }

    [Fact]
    public void The_lookup_gets_the_first_name_a_member_is_described_by()
    {
        Renaming source = new();
        _ = Assert.Throws<Reported>(() => Reading.Read<ReaderAliased>(source, """{"code": "bad"}"""));

        Assert.Equal(["code", "id", "title", "label", "name"], source.Lookups.Single(names => names.Contains("code")));
    }

    [Fact]
    public void A_target_the_source_cannot_build_is_not_built_and_says_what_is_missing()
    {
        TokenSource source = new();

        Assert.False(source.TryFor<TokenRead<ReaderNoRead>>(out TokenRead<ReaderNoRead>? none));
        Assert.Null(none);
        Assert.False(source.TryFor<TokenRead<Guid>>(out _));
        Assert.False(source.TryFor<TokenRead<ReaderAbstract>>(out _));
        Assert.False(source.TryFor<TokenRead<ReaderWithKeyless>>(out _));
        Assert.False(source.TryFor<TokenRead<Dictionary<int, string>>>(out _));
        Assert.False(source.TryFor<TokenRead<Queue<int>>>(out _));
        Assert.False(source.TryFor<TokenRead<object>>(out _));
        Assert.False(source.TryFor<TokenRead<int[,]>>(out _));
        Assert.False(source.TryFor<TokenRead<List<Guid>>>(out _));
        Assert.True(source.TryFor<TokenRead<ReaderOrder>>(out _));

        Assert.Contains("Guid", Assert.Throws<InvalidOperationException>(source.For<TokenRead<ReaderNoRead>>).Message);
        Assert.Contains("Dictionary<Int32, String>", Assert.Throws<InvalidOperationException>(source.For<TokenRead<ReaderWithKeyless>>).Message);
        Assert.Contains("abstract", Assert.Throws<InvalidOperationException>(source.For<TokenRead<ReaderAbstract>>).Message);
        Assert.Contains("Queue<Int32>", Assert.Throws<InvalidOperationException>(source.For<TokenRead<Queue<int>>>).Message);
    }

    [Fact]
    public void A_source_without_items_members_or_entries_does_not_build_what_needs_them()
    {
        Bare source = new();

        Assert.True(source.TryFor<TokenRead<int>>(out _));
        Assert.False(source.TryFor<TokenRead<List<int>>>(out _));
        Assert.False(source.TryFor<TokenRead<ReaderLine>>(out _));
        Assert.False(source.TryFor<TokenRead<Dictionary<string, int>>>(out _));

        string message = Assert.Throws<InvalidOperationException>(source.For<TokenRead<List<int>>>).Message;
        Assert.Contains("Items", message);
        Assert.Contains("Members", Assert.Throws<InvalidOperationException>(source.For<TokenRead<ReaderLine>>).Message);
        Assert.Contains("Entries", Assert.Throws<InvalidOperationException>(source.For<TokenRead<Dictionary<string, int>>>).Message);
    }

    [Fact]
    public void A_source_without_a_null_test_builds_nothing()
    {
        NoNull source = new();

        Assert.False(source.TryFor<TokenRead<int>>(out _));
        Assert.Contains("Null", Assert.Throws<InvalidOperationException>(source.For<TokenRead<int>>).Message);
    }

    [Fact]
    public void A_member_with_more_than_one_name_needs_a_way_to_skip()
    {
        NoSkip source = new();

        Assert.True(source.TryFor<TokenRead<ReaderLine>>(out _));
        Assert.False(source.TryFor<TokenRead<ReaderAliased>>(out _));
        Assert.Contains("Skip", Assert.Throws<InvalidOperationException>(source.For<TokenRead<ReaderAliased>>).Message);
    }

    [Fact]
    public void A_failed_compile_leaves_nothing_behind_and_can_be_asked_again()
    {
        TokenSource source = new();

        Assert.False(source.TryFor<TokenRead<ReaderNoRead>>(out _));
        Assert.False(source.TryFor<TokenRead<ReaderNoRead>>(out _));
        Assert.True(source.TryFor<TokenRead<ReaderLine>>(out _));
    }

    [Fact]
    public void A_wrong_delegate_type_is_refused_by_for_and_by_try_for()
    {
        TokenSource source = new();

        Assert.Throws<ArgumentException>(source.For<Func<int>>);
        Assert.Throws<ArgumentException>(() => source.TryFor<Action<int>>(out _));
    }

    [Fact]
    public void A_lookup_that_gives_the_wrong_class_is_reported_as_the_sources_mistake()
    {
        WrongLookup source = new();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(source.For<TokenRead<ReaderLine>>);
        Assert.Contains("Lookup", error.Message);
        Assert.Throws<InvalidOperationException>(() => source.TryFor<TokenRead<ReaderLine>>(out _));
    }

    [Fact]
    public void An_open_read_that_gives_the_wrong_delegate_is_reported_as_the_sources_mistake()
    {
        WrongOpen source = new();

        Assert.Contains("ReaderColor", Assert.Throws<InvalidOperationException>(source.For<TokenRead<ReaderColor>>).Message);
    }

    [Fact]
    public void A_failure_of_the_reader_inside_a_nested_object_is_named_by_that_object()
    {
        DataException error = Fails<ReaderOrderWrapper>("""{"Orders": [{"Customer": {"Id": true}}]}""");

        Assert.Equal("ReaderCustomer could not be read: Unexpected 't'.", error.Message);
    }

    /// <summary>Reports in its own words, leaves a member out, renames members to lower case.</summary>
    private sealed class Renaming : TokenSource
    {
        protected override bool Includes(System.Reflection.MemberInfo member) => member.Name != nameof(ReaderHidden.Secret);

        protected override IReadOnlyList<string> NamesOf(System.Reflection.MemberInfo member, IReadOnlyList<string> names)
            => [.. names.Select(name => name.ToLowerInvariant())];

        protected override string Describe(string name) => $"<{name}>";

        protected override Exception Failed(Exception error, string what) => new Reported(what, error);
    }

    private sealed class Reported(string message, Exception inner) : Exception(message, inner);

    private sealed class Bare : ReaderSource
    {
        public Bare()
            : base(typeof(TokenRead<>))
        {
            Value(new TokenRead<int>(TokenReads.Int));
            Null(new TokenIsNull(TokenReads.IsNull));
        }

        protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);
    }

    private sealed class NoNull : ReaderSource
    {
        public NoNull()
            : base(typeof(TokenRead<>))
        {
            Value(new TokenRead<int>(TokenReads.Int));
        }

        protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);
    }

    private sealed class NoSkip : ReaderSource
    {
        public NoSkip()
            : base(typeof(TokenRead<>))
        {
            Value(new TokenRead<int>(TokenReads.Int));
            Value(new TokenRead<string>(TokenReads.Text));
            Null(new TokenIsNull(TokenReads.IsNull));
            Members(new TokenBegin(TokenReads.BeginObject), new TokenNextMember(TokenReads.NextMember));
        }

        protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);
    }

    private sealed class WrongLookup : TokenSource
    {
        protected override object Lookup(IReadOnlyList<string> names) => "not names";
    }

    private sealed class WrongOpen : ReaderSource
    {
        public WrongOpen()
            : base(typeof(TokenRead<>))
        {
            Value(static type => type.IsEnum ? new TokenRead<int>(TokenReads.Int) : null);
            Null(new TokenIsNull(TokenReads.IsNull));
        }

        protected override object Lookup(IReadOnlyList<string> names) => new TokenNames(names);
    }
}
