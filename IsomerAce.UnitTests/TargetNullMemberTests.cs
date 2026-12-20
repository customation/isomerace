using System.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// <c>PutNull(put, members: false)</c>: a member, a flattened member or a
/// column that holds null is left out, and the null put is used only for an
/// entry of a dictionary whose value is null.
/// </summary>
public sealed class TargetNullMemberTests
{
    private sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    private sealed class Person
    {
        public string? Name { get; set; }

        public int? Age { get; set; }

        public Address? Address { get; set; }

        public List<int>? Scores { get; set; }

        public object? Extra { get; set; }

        public Dictionary<string, string?>? Notes { get; set; }
    }

    private sealed class Outer
    {
        public string? Before { get; set; }

        public Inner? Inner { get; set; }

        public string? After { get; set; }
    }

    private sealed class Inner
    {
        public string? A { get; set; }

        public Dictionary<string, Address?>? Places { get; set; }
    }

    private static ProbeTarget Omitting(bool nested = true) => new(new ProbeOptions { NullMembers = false, Nested = nested });

    private static ProbeTarget Writing(bool nested = true) => new(new ProbeOptions { NullMembers = true, Nested = nested });

    [Fact]
    public void ANullMemberIsLeftOutAndAPresentOneIsWritten()
    {
        Person person = new() { Name = "Ada" };

        Assert.Equal("{N:Name:string=Ada;}", Omitting().Text(person));
    }

    [Fact]
    public void TheDefaultWritesEveryNull()
    {
        Person person = new() { Name = "Ada" };

        string expected = "{N:Name:string=Ada;N:Age:null;N:Address:null;N:Scores:null;N:Extra:null;N:Notes:null;}";

        Assert.Equal(expected, Writing().Text(person));
        Assert.Equal(expected, new ProbeTarget().Text(person));
    }

    [Fact]
    public void ANullNullableAnObjectACollectionAndAnObjectValueAreLeftOut()
    {
        Person person = new() { Name = "Ada", Age = 3, Scores = [1] };

        Assert.Equal("{N:Name:string=Ada;N:Age:int=3;N:Scores[int 1;]}", Omitting().Text(person));
    }

    [Fact]
    public void ADbNullHeldAsAnObjectIsLeftOut()
    {
        Person person = new() { Name = "Ada", Extra = DBNull.Value };

        Assert.Equal("{N:Name:string=Ada;}", Omitting().Text(person));
        Assert.Equal("{N:Name:string=Ada;N:Age:null;N:Address:null;N:Scores:null;N:Extra:null;N:Notes:null;}", Writing().Text(person));
    }

    [Fact]
    public void AnObjectHeldAsAnObjectIsStillWritten()
    {
        Person person = new() { Extra = 5 };

        Assert.Equal("{N:Extra:int=5;}", Omitting().Text(person));
    }

    [Fact]
    public void ANullObjectWithANestedScopeIsLeftOutAndNoScopeIsBegun()
    {
        Person person = new() { Address = null };
        Person withAddress = new() { Address = new Address { City = "Oslo" } };

        Assert.Equal("{}", Omitting().Text(person));
        Assert.Equal("{N:Address{N:City:string=Oslo;}}", Omitting().Text(withAddress));
    }

    [Fact]
    public void AFlattenedMemberThatIsNullIsLeftOutForEachOfItsValues()
    {
        Person person = new() { Name = "Ada" };
        Person withAddress = new() { Address = new Address { City = "Oslo" } };

        Assert.Equal("{N:Name:string=Ada;}", Omitting(nested: false).Text(person));
        Assert.Equal("{N:AddressCity:string=Oslo;}", Omitting(nested: false).Text(withAddress));
        Assert.Equal(
            "{N:Name:string=Ada;N:Age:null;N:AddressCity:null;N:AddressStreet:null;N:Scores:null;N:Extra:null;}",
            Writing(nested: false).Text(person));
    }

    [Fact]
    public void ANullEntryOfADictionaryIsWrittenWhateverItIs()
    {
        Dictionary<string, string?> strings = new() { ["a"] = "x", ["b"] = null };
        Dictionary<string, Address?> addresses = new() { ["a"] = new Address { City = "Oslo" }, ["b"] = null };
        Dictionary<string, int?> numbers = new() { ["a"] = 1, ["b"] = null };
        Dictionary<string, object?> objects = new() { ["a"] = 1, ["b"] = null, ["c"] = DBNull.Value };
        Dictionary<string, List<int>?> lists = new() { ["a"] = [1], ["b"] = null };

        ProbeTarget target = Omitting();

        Assert.Equal("{a:string=x;b:null;}", Unprefixed(target.Text(strings)));
        Assert.Equal("{a{City:string=Oslo;}b:null;}", Unprefixed(target.Text(addresses)));
        Assert.Equal("{a:int=1;b:null;}", Unprefixed(target.Text(numbers)));
        Assert.Equal("{a:int=1;b:null;c:null;}", Unprefixed(target.Text(objects)));
        Assert.Equal("{a[int 1;]b:null;}", Unprefixed(target.Text(lists)));
    }

    private static string Unprefixed(string text) => text.Replace("N:", string.Empty);

    [Fact]
    public void ANullEntryInADictionaryMemberIsWrittenAndANullMemberIsNot()
    {
        Person person = new() { Name = "Ada", Notes = new() { ["a"] = null, ["b"] = "x" } };

        Assert.Equal("{N:Name:string=Ada;N:Notes{N:a:null;N:b:string=x;}}", Omitting().Text(person));
    }

    [Fact]
    public void OmittingNestsInEachOther()
    {
        Outer outer = new()
        {
            Inner = new Inner { A = null, Places = new() { ["home"] = new Address { City = "Oslo" }, ["work"] = null } },
        };

        Assert.Equal(
            "{N:Inner{N:Places{N:home{N:City:string=Oslo;}N:work:null;}}}",
            Omitting().Text(outer));

        Assert.Equal(
            "{N:Before:null;N:Inner{N:A:null;N:Places{N:home{N:City:string=Oslo;N:Street:null;}N:work:null;}}N:After:null;}",
            Writing().Text(outer));
    }

    [Fact]
    public void ANullInnerObjectAndAnEmptyInnerObjectDiffer()
    {
        Assert.Equal("{}", Omitting().Text(new Outer { Inner = null }));
        Assert.Equal("{N:Inner{}}", Omitting().Text(new Outer { Inner = new Inner() }));
    }

    [Fact]
    public void ANullElementIsStillANullElement()
    {
        List<string?> strings = ["a", null];

        Assert.Equal("[string a;null;]", Omitting().TextOfAll(strings));
    }

    [Fact]
    public void ANullItemIsStillAnElement()
    {
        Assert.Equal("null;", Omitting().Text<Person?>(null));
    }

    [Fact]
    public void ANullColumnOfATableIsLeftOut()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "Ada");
        table.Rows.Add(2, DBNull.Value);

        Assert.Equal("[{N:Id:int=1;N:Name:string=Ada;}{N:Id:int=2;}]", Omitting().TextOfAll(table));
        Assert.Equal("[{N:Id:int=1;N:Name:string=Ada;}{N:Id:int=2;N:Name:null;}]", Writing().TextOfAll(table));
    }

    [Fact]
    public void ANullColumnOfAReaderIsLeftOut()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, DBNull.Value);
        table.Rows.Add(2, "Bo");

        Assert.Equal("[{N:Id:int=1;}{N:Id:int=2;N:Name:string=Bo;}]", Omitting().TextOfAll(table.CreateDataReader()));
        Assert.Equal("[{N:Id:int=1;N:Name:null;}{N:Id:int=2;N:Name:string=Bo;}]", Writing().TextOfAll(table.CreateDataReader()));
    }

    [Fact]
    public void ARowWrittenOnItsOwnLeavesOutItsNulls()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, DBNull.Value);

        Assert.Equal("{N:Id:int=1;}", Omitting().Text(table.Rows[0]));
    }

    [Fact]
    public void TheNamesAndWhatIsLeftOutAreTheSameWhateverTheNullPutDoes()
    {
        Assert.Equal(Writing().Names<Person>(), Omitting().Names<Person>());
        Assert.Equal(Writing().Unwritten<Person>(), Omitting().Unwritten<Person>());
    }

    [Fact]
    public void ANullPutThatIsNotRegisteredLeavesEveryNullOut()
    {
        ProbeTarget target = new(new ProbeOptions { NullMembers = null });
        Dictionary<string, string?> strings = new() { ["a"] = null, ["b"] = "x" };

        Assert.Equal("{N:Name:string=Ada;}", target.Text(new Person { Name = "Ada" }));
        Assert.Equal("{N:b:string=x;}", target.Text(strings));
    }

    [Fact]
    public void ALaterRegistrationReplacesTheEarlierOnesChoice()
    {
        Assert.Equal("{Name:string=Ada;}", LastWins(first: true, second: false).Text(new Person { Name = "Ada" }));
        Assert.Equal(
            "{Name:string=Ada;Age:null;Address:null;Scores:null;Extra:null;Notes:null;}",
            LastWins(first: false, second: true).Text(new Person { Name = "Ada" }));
    }

    private static TwiceNullTarget LastWins(bool first, bool second) => new(first, second);

    private sealed class TwiceNullTarget : Target<System.Text.StringBuilder, string>
    {
        public TwiceNullTarget(bool first, bool second)
            : base(name => name)
        {
            Put<string>((writer, name, value) => writer.Append(name).Append(":string=").Append(value).Append(';'));
            Put<int>((writer, name, value) => writer.Append(name).Append(":int=").Append(value).Append(';'));
            PutElement<int>((writer, value) => writer.Append("int ").Append(value).Append(';'));
            PutNull((writer, name) => writer.Append("first ").Append(name).Append(';'), first);
            PutNull((writer, name) => writer.Append(name).Append(":null;"), second);
            Item(writer => writer.Append('{'), writer => writer.Append('}'));
            Nested((writer, name) => writer.Append(name).Append('{'), writer => writer.Append('}'));
            Collection((writer, name) => writer.Append(name).Append('['), writer => writer.Append(']'));
        }

        public string Text<TSource>(TSource item)
        {
            System.Text.StringBuilder writer = new();
            Mapper.Write(item, To(writer));
            return writer.ToString();
        }
    }
}
