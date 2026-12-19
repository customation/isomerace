using IsomerAce.Data;
using System.Data.Common;
using System.Reflection;

namespace IsomerAce.UnitTests;

// Declared here, inside the namespace: the namespace IsomerAce.Json would otherwise be what the name means.
using Json = IsomerAce.Json.Json;

/// <summary>
/// A source declared as an interface has the members of every interface it
/// inherits, wherever the members of a source are listed or looked up.
/// Every pair that is configured uses types no other test uses: Configure is
/// static per pair.
/// </summary>
public sealed class InterfaceSourceTests
{
    // ---- three levels ------------------------------------------------------------------------

    public interface IEntity
    {
        string Id { get; }
    }

    public interface INamed : IEntity
    {
        string Name { get; }
    }

    public interface IStepInfo
    {
        string Title { get; }
    }

    public interface IBlueprint : INamed
    {
        IReadOnlyList<IStepInfo> Steps { get; }

        int Version { get; }
    }

    public sealed class StepModel
    {
        public string? Title { get; set; }
    }

    public sealed class BlueprintModel
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public int Version { get; set; }

        public List<StepModel> Steps { get; set; } = [];
    }

    private sealed class Step(string title) : IStepInfo
    {
        public string Title => title;
    }

    private sealed class ClassBlueprint : IBlueprint
    {
        public string Id => "b1";

        public string Name => "first";

        public int Version => 3;

        public IReadOnlyList<IStepInfo> Steps { get; } = [new Step("a"), new Step("b")];
    }

    private struct StructBlueprint : IBlueprint
    {
        public readonly string Id => "s1";

        public readonly string Name => "struct";

        public readonly int Version => 4;

        public readonly IReadOnlyList<IStepInfo> Steps => [new Step("c")];
    }

    private sealed class ExplicitBlueprint : IBlueprint
    {
        string IEntity.Id => "e1";

        string INamed.Name => "explicit";

        int IBlueprint.Version => 5;

        IReadOnlyList<IStepInfo> IBlueprint.Steps => [];
    }

    private static void AssertBlueprint(BlueprintModel model, string id, string name, int version, params string[] steps)
    {
        Assert.Equal(id, model.Id);
        Assert.Equal(name, model.Name);
        Assert.Equal(version, model.Version);
        Assert.Equal(steps, model.Steps.Select(step => step.Title));
    }

    [Fact]
    public void TheMembersOfEveryInheritedInterfaceAreMapped()
    {
        AssertBlueprint(Mapper<IBlueprint, BlueprintModel>.Map(new ClassBlueprint()), "b1", "first", 3, "a", "b");
    }

    [Fact]
    public void AStructBoxedAsTheInterfaceIsMapped()
    {
        IBlueprint boxed = new StructBlueprint();

        AssertBlueprint(Mapper<IBlueprint, BlueprintModel>.Map(boxed), "s1", "struct", 4, "c");
    }

    [Fact]
    public void AnExplicitImplementationIsMapped()
    {
        AssertBlueprint(Mapper<IBlueprint, BlueprintModel>.Map(new ExplicitBlueprint()), "e1", "explicit", 5);
    }

    [Fact]
    public void TheMembersOfAnInheritedInterfaceCanBeAskedForOnTheMiddleInterface()
    {
        INamed named = new ClassBlueprint();
        NamedModel model = Mapper<INamed, NamedModel>.Map(named);

        Assert.Equal("b1", model.Id);
        Assert.Equal("first", model.Name);
    }

    public sealed class NamedModel
    {
        public string? Id { get; set; }

        public string? Name { get; set; }
    }

    // ---- diamond -----------------------------------------------------------------------------

    public interface IBase
    {
        int Root { get; }
    }

    public interface ILeft : IBase
    {
        string Left { get; }
    }

    public interface IRight : IBase
    {
        string Right { get; }
    }

    public interface IBottom : ILeft, IRight
    {
        string Bottom { get; }
    }

    public sealed class DiamondModel
    {
        public int Root { get; set; }

        public string? Left { get; set; }

        public string? Right { get; set; }

        public string? Bottom { get; set; }
    }

    private sealed class Diamond : IBottom
    {
        public int Root => 7;

        public string Left => "l";

        public string Right => "r";

        public string Bottom => "b";
    }

    [Fact]
    public void ADiamondGivesEachMemberOnce()
    {
        DiamondModel model = Mapper<IBottom, DiamondModel>.Map(new Diamond());

        Assert.Equal(7, model.Root);
        Assert.Equal("l", model.Left);
        Assert.Equal("r", model.Right);
        Assert.Equal("b", model.Bottom);
        Assert.Equal(["Bottom", "Left", "Right", "Root"], Names(typeof(IBottom)).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Equal(4, Names(typeof(IBottom)).Count);
    }

    private static List<string> Names(Type type)
        => [.. ReadableNames(type)];

    private static IEnumerable<string> ReadableNames(Type type)
    {
        Type binding = typeof(Mapper<>).Assembly.GetType("IsomerAce.SourceBinding")!;
        MethodInfo readable = binding.GetMethod("Readable", BindingFlags.Public | BindingFlags.Static)!;
        return ((IEnumerable<MemberInfo>)readable.Invoke(null, [type])!).Select(member => member.Name);
    }

    // ---- the same name more than once --------------------------------------------------------

    public interface IWithCode
    {
        int Code { get; }

        string Kind { get; }
    }

    public interface IRecoded : IWithCode
    {
        new string Code { get; }
    }

    public interface IRecodedAgain : IRecoded
    {
        new long Code { get; }
    }

    public sealed class CodeModel
    {
        public string? Code { get; set; }

        public string? Kind { get; set; }
    }

    public sealed class LongCodeModel
    {
        public long Code { get; set; }
    }

    private sealed class Recoded : IRecoded
    {
        public int Code => 1;

        string IRecoded.Code => "text";

        public string Kind => "k";
    }

    private sealed class RecodedAgain : IRecodedAgain
    {
        int IWithCode.Code => 1;

        string IRecoded.Code => "text";

        public long Code => 99;

        public string Kind => "k";
    }

    [Fact]
    public void ANameDeclaredAgainWithNewIsTheNearestOne()
    {
        CodeModel model = Mapper<IRecoded, CodeModel>.Map(new Recoded());

        Assert.Equal("text", model.Code);
        Assert.Equal("k", model.Kind);
        Assert.Equal(99, Mapper<IRecodedAgain, LongCodeModel>.Map(new RecodedAgain()).Code);
        Assert.Equal(["Code", "Kind"], Names(typeof(IRecodedAgain)).OrderBy(name => name, StringComparer.Ordinal));
    }

    public interface IAlpha
    {
        string Tag { get; }
    }

    public interface IBeta
    {
        string Tag { get; }
    }

    public interface IBothOrdered : IBeta, IAlpha
    {
    }

    public interface IBothOther : IAlpha, IBeta
    {
    }

    public interface IBothDeeper : IBothOrdered
    {
        string Tag2 { get; }
    }

    public sealed class TagModel
    {
        public string? Tag { get; set; }
    }

    private sealed class Both : IBothOrdered, IBothOther, IBothDeeper
    {
        string IAlpha.Tag => "alpha";

        string IBeta.Tag => "beta";

        public string Tag2 => "two";
    }

    [Fact]
    public void TwoUnrelatedInterfacesWithOneNameGiveTheOneWhoseNameIsFirstInOrdinalOrder()
    {
        // The order the interfaces are listed in does not decide: IAlpha sorts before IBeta.
        Assert.Equal("alpha", Mapper<IBothOrdered, TagModel>.Map(new Both()).Tag);
        Assert.Equal("alpha", Mapper<IBothOther, TagModel>.Map(new Both()).Tag);
        Assert.Equal("alpha", Mapper<IBothDeeper, TagModel>.Map(new Both()).Tag);
    }

    public interface IMoreSpecific : IBeta
    {
        new string Tag { get; }
    }

    private sealed class MoreSpecific : IMoreSpecific
    {
        string IBeta.Tag => "beta";

        public string Tag => "specific";
    }

    [Fact]
    public void ARedeclarationBeatsTheInheritedNameWhateverTheOrder()
    {
        Assert.Equal("specific", Mapper<IMoreSpecific, TagModel>.Map(new MoreSpecific()).Tag);
    }

    // ---- flattened names, nested members, elements -----------------------------------------

    public interface IParty : IEntity
    {
        string Name { get; }
    }

    public interface IPerson : IParty
    {
        IAddress Address { get; }
    }

    public interface IAddressBase
    {
        string City { get; }
    }

    public interface IAddress : IAddressBase
    {
        string Street { get; }
    }

    public interface IOrder : IEntity
    {
        IPerson Customer { get; }

        IReadOnlyList<IPerson> Contacts { get; }
    }

    public sealed class FlatOrder
    {
        public string? Id { get; set; }

        public string? CustomerName { get; set; }

        public string? CustomerAddressCity { get; set; }

        public string? CustomerAddressStreet { get; set; }
    }

    public sealed class PersonModel
    {
        public string? Id { get; set; }

        public string? Name { get; set; }

        public AddressModel? Address { get; set; }
    }

    public sealed class AddressModel
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    public sealed class NestedOrder
    {
        public string? Id { get; set; }

        public PersonModel? Customer { get; set; }

        public List<PersonModel> Contacts { get; set; } = [];
    }

    private sealed class Address(string city, string street) : IAddress
    {
        public string City => city;

        public string Street => street;
    }

    private sealed class Person(string id, string name, IAddress address) : IPerson
    {
        public string Id => id;

        public string Name => name;

        public IAddress Address => address;
    }

    private sealed class Order(IPerson customer, params IPerson[] contacts) : IOrder
    {
        public string Id => "o1";

        public IPerson Customer => customer;

        public IReadOnlyList<IPerson> Contacts => contacts;
    }

    private static Order SampleOrder()
        => new(new Person("p1", "Ada", new Address("Oslo", "Main")), new Person("p2", "Bo", new Address("Bergen", "Quay")));

    [Fact]
    public void FlattenedNamesReachMembersInheritedByAnInterfaceTypedMember()
    {
        FlatOrder model = Mapper<IOrder, FlatOrder>.Map(SampleOrder());

        Assert.Equal("o1", model.Id);
        Assert.Equal("Ada", model.CustomerName);
        Assert.Equal("Oslo", model.CustomerAddressCity);
        Assert.Equal("Main", model.CustomerAddressStreet);
    }

    [Fact]
    public void NestedMembersAndElementsTypedAsInterfacesKeepTheirInheritedMembers()
    {
        NestedOrder model = Mapper<IOrder, NestedOrder>.Map(SampleOrder());

        Assert.Equal("o1", model.Id);
        Assert.Equal("p1", model.Customer!.Id);
        Assert.Equal("Ada", model.Customer.Name);
        Assert.Equal("Oslo", model.Customer.Address!.City);
        Assert.Equal("Main", model.Customer.Address.Street);
        PersonModel contact = Assert.Single(model.Contacts);
        Assert.Equal("p2", contact.Id);
        Assert.Equal("Bergen", contact.Address!.City);
    }

    [Fact]
    public void TheOneTypeFrontMapsAnInterfaceSource()
    {
        Assert.Equal("Ada", Mapper<FlatOrder>.Map<IOrder>(SampleOrder()).CustomerName);
        AssertBlueprint(Mapper<BlueprintModel>.Map<IBlueprint>(new ClassBlueprint()), "b1", "first", 3, "a", "b");
    }

    [Fact]
    public void AnObjectSourceHasItsRuntimeTypeAndNeedsNoInterfaceWalk()
    {
        AssertBlueprint(Mapper<BlueprintModel>.Map((object)new ClassBlueprint()), "b1", "first", 3, "a", "b");
    }

    [Fact]
    public void AnExistingTargetIsFilledFromAnInterface()
    {
        BlueprintModel target = new() { Version = 1 };

        BlueprintModel result = Mapper<IBlueprint, BlueprintModel>.Map(new ClassBlueprint(), target);

        Assert.Same(target, result);
        AssertBlueprint(target, "b1", "first", 3, "a", "b");
    }

    [Fact]
    public void TheOneTypeFrontFillsFromAnInterface()
    {
        BlueprintModel target = new();

        Mapper<BlueprintModel>.Map<IBlueprint>(new StructBlueprint(), target);

        AssertBlueprint(target, "s1", "struct", 4, "c");
    }

    [Fact]
    public void AMapAllOfInterfaceItemsGivesEachOne()
    {
        List<BlueprintModel> models = Mapper<IBlueprint, BlueprintModel>.MapAll(new IBlueprint[] { new ClassBlueprint(), new ExplicitBlueprint() });

        Assert.Equal(["b1", "e1"], models.Select(model => model.Id));
        Assert.Equal(["first", "explicit"], models.Select(model => model.Name));
    }

    // ---- folding -----------------------------------------------------------------------------

    public interface IHead
    {
        int Id { get; }

        string Customer { get; }
    }

    public interface ILineRow
    {
        int LinesId { get; }

        string LinesProduct { get; }
    }

    public interface IFlatRow : IHead, ILineRow
    {
    }

    public sealed class FoldedOrder
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<FoldedLine> Lines { get; set; } = [];
    }

    public sealed class FoldedLine
    {
        public int Id { get; set; }

        public string? Product { get; set; }
    }

    private sealed record FlatRow(int Id, string Customer, int LinesId, string LinesProduct) : IFlatRow;

    [Fact]
    public void AListOfInterfaceItemsIsFoldedByTheInheritedMembersToo()
    {
        List<IFlatRow> rows =
        [
            new FlatRow(1, "Ada", 10, "pen"),
            new FlatRow(1, "Ada", 11, "ink"),
            new FlatRow(2, "Bo", 12, "pad"),
        ];

        List<FoldedOrder> orders = Mapper<IFlatRow, FoldedOrder>.MapAll(rows);

        Assert.Equal(2, orders.Count);
        Assert.Equal("Ada", orders[0].Customer);
        Assert.Equal(["pen", "ink"], orders[0].Lines.Select(line => line.Product));
        Assert.Equal([10, 11], orders[0].Lines.Select(line => line.Id));
        Assert.Equal(["pad"], orders[1].Lines.Select(line => line.Product));
    }

    // ---- Projection --------------------------------------------------------------------------

    [Fact]
    public void AProjectionOverAnInterfaceReadsTheInheritedMembers()
    {
        Func<IBlueprint, BlueprintModel> compiled = Mapper<IBlueprint, BlueprintModel>.Projection.Compile();
        List<IBlueprint> list = [new ClassBlueprint(), new StructBlueprint(), new ExplicitBlueprint()];

        List<BlueprintModel> models = [.. list.Select(compiled)];

        AssertBlueprint(models[0], "b1", "first", 3, "a", "b");
        AssertBlueprint(models[1], "s1", "struct", 4, "c");
        AssertBlueprint(models[2], "e1", "explicit", 5);
    }

    [Fact]
    public void AProjectionWithFlattenedNamesOverAnInterfaceWorks()
    {
        List<IOrder> list = [SampleOrder()];

        FlatOrder model = list.AsQueryable().Select(Mapper<IOrder, FlatOrder>.Projection).Single();

        Assert.Equal("Ada", model.CustomerName);
        Assert.Equal("Oslo", model.CustomerAddressCity);
    }

    // ---- writing through a target ------------------------------------------------------------

    [Fact]
    public void AnInterfaceTypedObjectIsWrittenWithTheInheritedMembers()
    {
        IBlueprint blueprint = new ClassBlueprint();

        Assert.Equal(
            """{"Id":"b1","Name":"first","Steps":[{"Title":"a"},{"Title":"b"}],"Version":3}""",
            Sorted(Json.Text(blueprint)));
    }

    [Fact]
    public void AnInterfaceTypedMemberIsWrittenWithTheInheritedMembers()
    {
        string text = Json.Text(new Holder { Person = new Person("p1", "Ada", new Address("Oslo", "Main")) });

        Assert.Equal(
            """{"Person":{"Address":{"City":"Oslo","Street":"Main"},"Id":"p1","Name":"Ada"}}""",
            Sorted(text));
    }

    public sealed class Holder
    {
        public IPerson? Person { get; set; }
    }

    /// <summary>The same JSON with the members of every object in ordinal order, so the text does not rest on the order a type lists its members in.</summary>
    private static string Sorted(string json)
    {
        using System.Text.Json.JsonDocument document = System.Text.Json.JsonDocument.Parse(json);
        System.Text.StringBuilder text = new();
        Write(text, document.RootElement);
        return text.ToString();
    }

    private static void Write(System.Text.StringBuilder text, System.Text.Json.JsonElement element)
    {
        switch (element.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                text.Append('{');
                bool first = true;

                foreach (System.Text.Json.JsonProperty property in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    text.Append(first ? "" : ",").Append('"').Append(property.Name).Append("\":");
                    Write(text, property.Value);
                    first = false;
                }

                text.Append('}');
                break;

            case System.Text.Json.JsonValueKind.Array:
                text.Append('[');
                bool firstItem = true;

                foreach (System.Text.Json.JsonElement item in element.EnumerateArray())
                {
                    text.Append(firstItem ? "" : ",");
                    Write(text, item);
                    firstItem = false;
                }

                text.Append(']');
                break;

            default:
                text.Append(element.GetRawText());
                break;
        }
    }

    // ---- ObjectReader ------------------------------------------------------------------------

    public interface IRowBase
    {
        int Id { get; }
    }

    public interface IRowMiddle : IRowBase
    {
        string Label { get; }
    }

    public interface IRowCell : IRowMiddle
    {
        decimal Amount { get; }

        IAddress? Nested { get; }
    }

    private sealed class RowCell : IRowCell
    {
        public int Id => 5;

        public string Label => "five";

        public decimal Amount => 2.5m;

        public IAddress? Nested => null;
    }

    private static DbDataReader ObjectsAsRows<T>(IEnumerable<T> rows)
    {
        Type type = typeof(Csv).Assembly.GetType("IsomerAce.Data.ObjectReader`1")!.MakeGenericType(typeof(T));
        return (DbDataReader)Activator.CreateInstance(type, rows)!;
    }

    [Fact]
    public void TheObjectReaderHasAColumnForEveryInheritedMemberThatHoldsOneValue()
    {
        using DbDataReader reader = ObjectsAsRows<IRowCell>([new RowCell()]);

        Assert.Equal(["Amount", "Id", "Label"], Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).OrderBy(name => name, StringComparer.Ordinal));
        Assert.True(reader.Read());
        Assert.Equal(5, reader.GetInt32(reader.GetOrdinal("Id")));
        Assert.Equal("five", reader.GetString(reader.GetOrdinal("Label")));
        Assert.Equal(2.5m, reader.GetDecimal(reader.GetOrdinal("Amount")));
    }

    // ---- classes are as they were ------------------------------------------------------------

    public class Parent
    {
        public int Id { get; set; }

        public string? Name { get; set; }
    }

    public sealed class Child : Parent
    {
        public string? Extra { get; set; }
    }

    public sealed class ChildModel
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public string? Extra { get; set; }
    }

    [Fact]
    public void AClassSourceGivesWhatItAlwaysGave()
    {
        ChildModel model = Mapper<Child, ChildModel>.Map(new Child { Id = 3, Name = "n", Extra = "x" });

        Assert.Equal(3, model.Id);
        Assert.Equal("n", model.Name);
        Assert.Equal("x", model.Extra);
    }

    [Fact]
    public void TheMembersListedForAClassAreThoseOfGetProperties()
    {
        Type[] types = [typeof(Child), typeof(Parent), typeof(ClassBlueprint), typeof(string), typeof(List<int>)];

        foreach (Type type in types)
        {
            IEnumerable<string> expected = type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(property => property.GetMethod?.IsPublic == true && property.GetIndexParameters().Length == 0)
                .Select(property => property.Name)
                .Distinct()
                .Concat(type.GetFields(BindingFlags.Public | BindingFlags.Instance).Select(field => field.Name));

            Assert.Equal(expected, ReadableNames(type));
        }
    }

    [Fact]
    public void AnInterfaceListsItsOwnMembersFirstThenTheNearerInheritedOnes()
    {
        Assert.Equal(["Steps", "Version", "Name", "Id"], ReadableNames(typeof(IBlueprint)));
        Assert.Equal(["Bottom", "Left", "Right", "Root"], ReadableNames(typeof(IBottom)));
    }
}
