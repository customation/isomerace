using System.Data;
using System.Reflection;

namespace IsomerAce.UnitTests;

/// <summary>
/// <c>Includes</c> and <c>NameOf</c>: which members of an object a target
/// writes, and under what name. Both are asked once for each member when a
/// method is compiled.
/// </summary>
public sealed class TargetMemberNameTests
{
    private sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    private sealed class Line
    {
        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    private sealed class Order
    {
        public int Id { get; set; }

        public string? Secret { get; set; }

        public string? Customer;

        public Address? Address { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed record Point(int X, int Y, string Label);

    private struct Pair
    {
        public int First;

        public int Second { get; set; }
    }

    private static ProbeTarget Without(params string[] members)
        => new(new ProbeOptions { Includes = member => Array.IndexOf(members, member.Name) < 0 });

    private static ProbeTarget Renaming(Func<MemberInfo, string, string> nameOf, bool nested = true)
        => new(new ProbeOptions { NameOf = nameOf, Nested = nested });

    private static Order Sample() => new()
    {
        Id = 1,
        Secret = "s",
        Customer = "Ada",
        Address = new Address { City = "Oslo", Street = "Main" },
        Lines = [new Line { Product = "Anvil", Quantity = 2 }],
    };

    [Fact]
    public void APropertyThatIsNotIncludedIsNotWritten()
    {
        Assert.Equal(
            "{N:Id:int=1;N:Address{N:City:string=Oslo;N:Street:string=Main;}N:Lines[{N:Product:string=Anvil;N:Quantity:int=2;}]N:Customer:string=Ada;}",
            Without("Secret").Text(Sample()));
    }

    [Fact]
    public void AFieldThatIsNotIncludedIsNotWritten()
    {
        Assert.StartsWith("{N:Id:int=1;N:Secret:string=s;N:Address{", Without("Customer").Text(Sample()), StringComparison.Ordinal);
        Assert.DoesNotContain("Customer", Without("Customer").Text(Sample()));
    }

    [Fact]
    public void AMemberIsWrittenUnderTheNameNameOfGives()
    {
        ProbeTarget target = Renaming((member, name) => member.Name == "Secret" ? "hidden" : "N:" + name);

        Assert.Contains("hidden:string=s;", target.Text(Sample()));
        Assert.DoesNotContain("N:Secret", target.Text(Sample()));
    }

    [Fact]
    public void AFieldIsRenamedToo()
    {
        ProbeTarget target = Renaming((member, name) => member is FieldInfo ? "field_" + name : "N:" + name);

        Assert.Contains("field_Customer:string=Ada;", target.Text(Sample()));
        Assert.Contains("N:Id:int=1;", target.Text(Sample()));
    }

    [Fact]
    public void ANestedObjectAndItsMembersAreRenamed()
    {
        ProbeTarget target = Renaming((member, name) => "R:" + name);

        Assert.Equal(
            "{R:Id:int=1;R:Secret:string=s;R:Address{R:City:string=Oslo;R:Street:string=Main;}R:Lines[{R:Product:string=Anvil;R:Quantity:int=2;}]R:Customer:string=Ada;}",
            target.Text(Sample()));
    }

    [Fact]
    public void AnObjectWrittenInThePlaceOfItsMemberIsAskedByTheFlattenedName()
    {
        ProbeTarget target = Renaming((member, name) => "R:" + name, nested: false);

        string text = target.Text(Sample());

        Assert.Contains("R:AddressCity:string=Oslo;R:AddressStreet:string=Main;", text);
        Assert.Contains("City:AddressCity", target.NameOfAsked);
        Assert.Contains("Street:AddressStreet", target.NameOfAsked);
        Assert.DoesNotContain("Address:Address", target.NameOfAsked);
    }

    [Fact]
    public void AMemberThatIsNotIncludedLeavesOutAnObjectWrittenInItsPlaceWhole()
    {
        ProbeTarget target = new(new ProbeOptions { Nested = false, Includes = member => member.Name != "Address" });

        string text = target.Text(Sample());

        Assert.DoesNotContain("Address", text);
        Assert.DoesNotContain("City", text);
        Assert.DoesNotContain("Street", text);
        Assert.Equal(["Id", "Secret", "Lines", "Customer"], target.Names<Order>());
    }

    [Fact]
    public void AMemberOfAnObjectWrittenInThePlaceOfItsMemberCanBeLeftOut()
    {
        ProbeTarget target = new(new ProbeOptions { Nested = false, Includes = member => member.Name != "Street" });

        Assert.Contains("N:AddressCity:string=Oslo;", target.Text(Sample()));
        Assert.DoesNotContain("Street", target.Text(Sample()));
        Assert.Equal(["Id", "Secret", "AddressCity", "Lines", "Customer"], target.Names<Order>());
    }

    [Fact]
    public void AMemberOfANestedObjectCanBeLeftOut()
    {
        Assert.Contains("N:Address{N:City:string=Oslo;}", Without("Street").Text(Sample()));
    }

    [Fact]
    public void AMemberOfAnElementOfACollectionCanBeLeftOutAndRenamed()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            Includes = member => member.Name != "Quantity",
            NameOf = (member, name) => member.Name == "Product" ? "item" : "N:" + name,
        });

        Assert.Contains("N:Lines[{item:string=Anvil;}]", target.Text(Sample()));
        Assert.Equal("[{item:string=Anvil;}]", target.TextOfAll(Sample().Lines));
    }

    [Fact]
    public void AnIncludedMemberOfAnObjectInACollectionOfObjectsIsAsked()
    {
        List<Line> lines = [new() { Product = "a", Quantity = 1 }, new() { Product = "b", Quantity = 2 }];

        Assert.Equal("[{N:Product:string=a;}{N:Product:string=b;}]", Without("Quantity").TextOfAll(lines));
    }

    [Fact]
    public void ARecordsPropertiesAreAsked()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            Includes = member => member.Name != "Y",
            NameOf = (member, name) => name.ToLowerInvariant(),
        });

        Assert.Equal("{x:int=1;label:string=p;}", target.Text(new Point(1, 2, "p")));
    }

    [Fact]
    public void AnAnonymousTypesPropertiesAreAsked()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            Includes = member => member.Name != "Hidden",
            NameOf = (member, name) => "a_" + name,
        });

        Assert.Equal("{a_Shown:int=1;}", target.Text(new { Shown = 1, Hidden = 2 }));
    }

    [Fact]
    public void AStructsFieldsAndPropertiesAreAsked()
    {
        ProbeTarget target = new(new ProbeOptions { Includes = member => member.Name != "First" });

        Assert.Equal("{N:Second:int=2;}", target.Text(new Pair { First = 1, Second = 2 }));
    }

    [Fact]
    public void AnObjectAsAnElementIsAsked()
    {
        ProbeTarget target = Without("Quantity");

        Assert.Equal("{N:Product:string=a;}", target.Text(new Line { Product = "a", Quantity = 3 }));
    }

    [Fact]
    public void ANamesListsTheNamesTheEngineHasBeforeNameOf()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            Includes = member => member.Name != "Secret",
            NameOf = (member, name) => "R:" + name,
        });

        Assert.Equal(["Id", "Address", "Lines", "Customer"], target.Names<Order>());
    }

    private sealed class Holder
    {
        public int Id { get; set; }

        public Dictionary<string, int> Counts { get; set; } = [];

        public Address? Address { get; set; }
    }

    [Fact]
    public void WhatIsLeftOutByTheTargetIsListedAndWhatIsLeftOutOnPurposeIsNot()
    {
        // No Nested: a dictionary member cannot be written, and is listed.
        ProbeTarget plain = new(new ProbeOptions { Nested = false });

        Assert.Equal(["Holder.Counts"], plain.Unwritten<Holder>());

        ProbeTarget onPurpose = new(new ProbeOptions { Nested = false, Includes = member => member.Name != "Counts" });

        Assert.Empty(onPurpose.Unwritten<Holder>());
        Assert.Equal(["Id", "AddressCity", "AddressStreet"], onPurpose.Names<Holder>());
    }

    [Fact]
    public void IncludesAndNameOfAreAskedOnceForEachMemberWhenAMethodIsCompiled()
    {
        ProbeTarget target = new(new ProbeOptions { Includes = member => member.Name != "Secret" });

        target.Text(Sample());

        int asked = target.IncludesAsked.Count;
        int named = target.NameOfAsked.Count;

        Assert.Equal(1, target.IncludesAsked.Count(member => member == "Order.Id"));
        Assert.Equal(1, target.IncludesAsked.Count(member => member == "Order.Secret"));
        Assert.Equal(1, target.IncludesAsked.Count(member => member == "Address.City"));
        Assert.DoesNotContain("Secret:Secret", target.NameOfAsked);
        Assert.Contains("Id:Id", target.NameOfAsked);

        for (int index = 0; index < 50; index++)
        {
            target.Text(Sample());
        }

        Assert.Equal(asked, target.IncludesAsked.Count);
        Assert.Equal(named, target.NameOfAsked.Count);
    }

    [Fact]
    public void ANameForAMemberThatIsNotIncludedIsNotAsked()
    {
        ProbeTarget target = Without("Secret");

        target.Text(Sample());

        Assert.DoesNotContain(target.NameOfAsked, entry => entry.StartsWith("Secret", StringComparison.Ordinal));
    }

    [Fact]
    public void TheKeysOfADictionaryTheColumnsOfARowAndTheNamesOfASourceAreNotMembers()
    {
        ProbeTarget target = new(new ProbeOptions { Includes = _ => true });
        Dictionary<string, int> counts = new() { ["Id"] = 1 };
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);

        target.Text(counts);
        target.TextOfAll(table);
        target.TextOfAll(table.CreateDataReader());

        Assert.Empty(target.IncludesAsked);
        Assert.Empty(target.NameOfAsked);
    }

    private sealed class WordsSource : Source<string[]>
    {
        protected override IReadOnlyList<string>? Names => ["First", "Second"];

        protected override SourceValue<string[]>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "First" => Of(static words => words[0], "The first word"),
            "Second" => Of(static words => words[1], "The second word"),
            _ => null,
        };
    }

    [Fact]
    public void TheNamesOfASourceOfOneOwnAreNamedByNameAndNotAsked()
    {
        ProbeTarget target = new(new ProbeOptions { Includes = _ => false, NameOf = (member, name) => "never" });
        System.Text.StringBuilder writer = new();

        Mapper.Write(new WordsSource().Item(["a", "b"]), target.To(writer));

        Assert.Equal("{N:First:string=a;N:Second:string=b;}", writer.ToString());
        Assert.Empty(target.IncludesAsked);
        Assert.Empty(target.NameOfAsked);
    }

    [Fact]
    public void AMemberThatIsNotIncludedIsNotAskedForItsValueEither()
    {
        ProbeTarget target = Without("Lines");

        Assert.DoesNotContain("Lines", target.Text(Sample()));
    }

    [Fact]
    public void ATargetThatOverridesNothingNamesEachMemberByTheNameFunctionOnceWhenCompiled()
    {
        PlainTarget target = new();

        target.Text(new Address { City = "Oslo", Street = "Main" });

        int calls = target.NameCalls.Count;

        Assert.Equal(2, calls);

        for (int index = 0; index < 20; index++)
        {
            Assert.Equal("{N:City:string=Oslo;N:Street:string=Main;}", target.Text(new Address { City = "Oslo", Street = "Main" }));
        }

        Assert.Equal(calls, target.NameCalls.Count);
    }

    [Fact]
    public void ThePlainTargetsNameOfIsTheNameFunction()
    {
        PlainTarget target = new();

        Assert.Equal("{N:Product:string=a;N:Quantity:int=0;}", target.Text(new Line { Product = "a" }));
    }

    [Fact]
    public void TheNameOfAMemberHeldAsAnObjectIsAsked()
    {
        ProbeTarget target = Renaming((member, name) => "R:" + name);
        object boxed = new Line { Product = "a", Quantity = 1 };

        Assert.Equal("{R:Product:string=a;R:Quantity:int=1;}", target.Text(boxed));
    }
}
