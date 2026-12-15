using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using System.Data.Common;
using System.Collections.ObjectModel;
using Customation.IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Edge cases of folding joined rows into parents with children: keys, the
/// order rows come in, NULLs, the shapes of elements and collections, names,
/// several collections, every entry point, and what is left alone.
/// </summary>
public sealed class FoldEdgeTests : IDisposable
{
    // ---- models -----------------------------------------------------------------------------

    private sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Line
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    private sealed class Mark
    {
        public int Id { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Grid
    {
        [Key]
        public int Row { get; set; }

        [Key]
        public int Col { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Parcel
    {
        public int ParcelId { get; set; }

        public List<Mark> Items { get; set; } = [];
    }

    private sealed class Part
    {
        public int PartId { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Kit
    {
        public int Id { get; set; }

        public List<Part> Parts { get; set; } = [];

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Coded
    {
        [Key]
        public string? Code { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Crate
    {
        [Key]
        public Guid Ref { get; set; }

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class FieldCrate
    {
        public int Id;

        public List<Mark> Marks = [];
    }

    private sealed class Labelled
    {
        [Key, Column("code")]
        public string? Sku { get; set; }

        public List<Tagged> Tags { get; set; } = [];

        public List<Mark> Marks { get; set; } = [];
    }

    private sealed class Tagged
    {
        [Key, SourceName("no")]
        public int Number { get; set; }

        public string? Label { get; set; }
    }

    private sealed class LazyOrder
    {
        public int Id { get; set; }

        public List<Line>? Lines { get; set; }
    }

    private sealed class Memo
    {
        public string? Text { get; set; }

        public int? Stars { get; set; }
    }

    private sealed class Folder
    {
        public int Id { get; set; }

        public List<Memo> Memos { get; set; } = [];
    }

    private sealed record Entry(int Id, string Label);

    private sealed class Binder
    {
        public int Id { get; set; }

        public List<Entry> Entries { get; set; } = [];
    }

    private sealed record Basket(int Id, string? Customer)
    {
        public List<Line> Lines { get; init; } = [];
    }

    private sealed class Maker
    {
        public string? Name { get; set; }
    }

    private sealed class Detail
    {
        public int Id { get; set; }

        public Maker? Maker { get; set; }
    }

    private sealed class Shelf
    {
        public int Id { get; set; }

        public List<Detail> Details { get; set; } = [];
    }

    private sealed class Sale
    {
        public int Id { get; set; }

        public Maker? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private enum Bulk
    {
        Small = 0,
        Big = 1,
    }

    private sealed class Piece
    {
        public int Id { get; set; }

        public int Count { get; set; }

        public Bulk Kind { get; set; }

        public int? Weight { get; set; }
    }

    private sealed class Pack
    {
        public int Id { get; set; }

        public List<Piece> Pieces { get; set; } = [];
    }

    private sealed class Holder<TLines>
    {
        public int Id { get; set; }

        public TLines? Lines { get; set; }
    }

    private sealed class FixedOrder
    {
        public int Id { get; set; }

        public List<Line> Lines { get; } = [];
    }

    private sealed class Seeded
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [new Line { Id = -1 }];
    }

    private sealed class Shipment
    {
        public int Id { get; set; }

        public Line[] Lines { get; set; } = [];
    }

    private sealed class Chest
    {
        public int Id { get; set; }

        [SourceName("items")]
        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Payment
    {
        public int Id { get; set; }

        public int Amount { get; set; }
    }

    private sealed class Till
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];

        public List<Payment> Payments { get; set; } = [];
    }

    private sealed class Ledger
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];

        public List<Memo> Memos { get; set; } = [];
    }

    private sealed class Client
    {
        [Key]
        public string? Name { get; set; }

        public List<Order> Orders { get; set; } = [];
    }

    private struct Sack
    {
        public int Id;

        public List<Line>? Lines;
    }

    private sealed class NoKeyAtAll
    {
        public string? Customer { get; set; }

        public int Number { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    // ---- setup and helpers ------------------------------------------------------------------

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public FoldEdgeTests()
    {
        _connection.Open();
        _connection.Execute("""
            create table Orders (Id integer primary key, Customer text);
            create table Lines (Id integer primary key, OrderId integer, Product text, Quantity integer);
            insert into Orders values (1, 'Ada'), (2, 'Bo'), (3, 'Cy');
            insert into Lines values (10, 1, 'nut', 4), (11, 1, 'bolt', 2), (12, 2, 'gear', 1);
            """);
    }

    public void Dispose() => _connection.Dispose();

    private const string OrdersWithLines = """
        select o.Id, o.Customer, l.Id as LinesId, l.Product as LinesProduct, l.Quantity as LinesQuantity
        from Orders o left join Lines l on l.OrderId = o.Id
        """;

    private const string Sorted = OrdersWithLines + " order by o.Id, l.Id";

    private SqliteDataReader Read(string sql)
    {
        SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteReader();
    }

    private static object Db(object? value) => value ?? DBNull.Value;

    private static object?[] Row(params object?[] values) => values;

    private static DataTable Build((string Name, Type Type)[] columns, params object?[][] rows)
    {
        DataTable table = new();

        foreach ((string name, Type type) in columns)
        {
            table.Columns.Add(name, type);
        }

        foreach (object?[] row in rows)
        {
            table.Rows.Add(row.Select(Db).ToArray());
        }

        return table;
    }

    /// <summary>Id, Customer, LinesId, LinesProduct, LinesQuantity; the customer and the line's values follow from the ids.</summary>
    private static DataTable OrderTable(params (int? Order, int? Line)[] rows)
        => Build(
            [("Id", typeof(int)), ("Customer", typeof(string)), ("LinesId", typeof(int)), ("LinesProduct", typeof(string)), ("LinesQuantity", typeof(int))],
            [.. rows.Select(row => Row(row.Order, row.Order is int o ? "c" + o : null, row.Line, row.Line is int l ? "p" + l : null, row.Line))]);

    /// <summary>One row per entry; the line of row i has the id 100 + i.</summary>
    private static DataTable Sequence(params int[] orders)
        => OrderTable([.. orders.Select((order, i) => ((int?)order, (int?)(100 + i)))]);

    private static string Shape(IEnumerable<Order> orders)
        => string.Join("|", orders.Select(order => $"{order.Id}:{string.Join(",", order.Lines.Select(line => line.Id))}"));

    private static string Ids(IEnumerable<Mark> marks) => string.Join(",", marks.Select(mark => mark.Id));

    // ---- 1. keys ----------------------------------------------------------------------------

    [Fact]
    public void ACompositeKeyOfTwoMarkedMembersMakesOneObjectPerPair()
    {
        DataTable table = Build(
            [("Row", typeof(int)), ("Col", typeof(int)), ("MarksId", typeof(int)), ("MarksLabel", typeof(string))],
            Row(1, 1, 1, "m1"), Row(1, 2, 2, "m2"), Row(1, 1, 3, "m3"), Row(2, 1, 4, "m4"));

        List<Grid> grids = Mapper<Grid>.MapAll(table);

        Assert.Equal("1.1:1,3|1.2:2|2.1:4", string.Join("|", grids.Select(grid => $"{grid.Row}.{grid.Col}:{Ids(grid.Marks)}")));
    }

    [Fact]
    public void AKeyNamedAfterTheClassIsFound()
    {
        DataTable table = Build(
            [("ParcelId", typeof(int)), ("ItemsId", typeof(int)), ("ItemsLabel", typeof(string))],
            Row(5, 1, "a"), Row(6, 2, "b"), Row(5, 3, "c"));

        List<Parcel> parcels = Mapper<Parcel>.MapAll(table);

        Assert.Equal([5, 6], parcels.Select(parcel => parcel.ParcelId));
        Assert.Equal("1,3", Ids(parcels[0].Items));
        Assert.Equal("2", Ids(parcels[1].Items));
    }

    [Fact]
    public void AnElementKeyNamedAfterItsClassRecognisesElementsThatComeAgain()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("PartsPartId", typeof(int)), ("PartsLabel", typeof(string)), ("MarksId", typeof(int)), ("MarksLabel", typeof(string))],
            Row(1, 5, "x", 7, "p"), Row(1, 5, "x", 8, "q"), Row(1, 6, "y", 7, "p"), Row(1, 6, "y", 8, "q"));

        Kit kit = Assert.Single(Mapper<Kit>.MapAll(table));

        Assert.Equal([5, 6], kit.Parts.Select(part => part.PartId));
        Assert.Equal("7,8", Ids(kit.Marks));
    }

    [Fact]
    public void ATextKeyIsComparedByCase()
    {
        DataTable table = Build(
            [("Code", typeof(string)), ("MarksId", typeof(int))],
            Row("a", 1), Row("A", 2), Row("a", 3), Row("A", 4), Row("b", 5));

        List<Coded> coded = Mapper<Coded>.MapAll(table);

        Assert.Equal(["a", "A", "b"], coded.Select(item => item.Code));
        Assert.Equal(["1,3", "2,4", "5"], coded.Select(item => Ids(item.Marks)));
    }

    [Fact]
    public void AGuidKeyFoldsRowsThatAreApart()
    {
        Guid first = Guid.NewGuid();
        Guid second = Guid.NewGuid();
        DataTable table = Build(
            [("Ref", typeof(Guid)), ("MarksId", typeof(int))],
            Row(first, 1), Row(second, 2), Row(first, 3));

        List<Crate> crates = Mapper<Crate>.MapAll(table);

        Assert.Equal([first, second], crates.Select(crate => crate.Ref));
        Assert.Equal(["1,3", "2"], crates.Select(crate => Ids(crate.Marks)));
    }

    [Fact]
    public void AKeyAndACollectionMayBeFields()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("MarksId", typeof(int))],
            Row(2, 1), Row(1, 2), Row(2, 3));

        List<FieldCrate> crates = Mapper<FieldCrate>.MapAll(table);

        Assert.Equal([2, 1], crates.Select(crate => crate.Id));
        Assert.Equal(["1,3", "2"], crates.Select(crate => Ids(crate.Marks)));
    }

    [Fact]
    public void AKeyMemberCanBeRenamedByColumnOrSourceName()
    {
        DataTable table = Build(
            [("code", typeof(string)), ("TagsNo", typeof(int)), ("TagsLabel", typeof(string)), ("MarksId", typeof(int))],
            Row("x", 1, "a", 7), Row("x", 1, "a", 8), Row("x", 2, "b", 7), Row("x", 2, "b", 8), Row("y", 3, "c", 9));

        List<Labelled> items = Mapper<Labelled>.MapAll(table);

        Assert.Equal(["x", "y"], items.Select(item => item.Sku));
        Assert.Equal([1, 2], items[0].Tags.Select(tag => tag.Number));
        Assert.Equal("7,8", Ids(items[0].Marks));
        Assert.Equal([3], items[1].Tags.Select(tag => tag.Number));
    }

    [Fact]
    public void ALongKeyColumnFillsAnIntMember()
    {
        DataTable table = Build(
            [("Id", typeof(long)), ("LinesId", typeof(long))],
            Row(1L, 10L), Row(1L, 11L), Row(2L, 12L));

        Assert.Equal("1:10,11|2:12", Shape(Mapper<Order>.MapAll(table)));
    }

    // ---- 2. order of rows -------------------------------------------------------------------

    [Fact]
    public void RisingKeysGiveObjectsInOrder()
        => Assert.Equal("1:100,101|2:102|3:103,104", Shape(Mapper<Order>.MapAll(Sequence(1, 1, 2, 3, 3))));

    [Fact]
    public void FallingKeysGiveObjectsInOrderOfAppearance()
        => Assert.Equal("3:100,101|2:102|1:103", Shape(Mapper<Order>.MapAll(Sequence(3, 3, 2, 1))));

    [Fact]
    public void AnEarlierKeyAfterARisingRunStillGivesThreeObjects()
        => Assert.Equal("1:100,103|2:101|3:102", Shape(Mapper<Order>.MapAll(Sequence(1, 2, 3, 1))));

    [Fact]
    public void ARisingKeyAfterAFallingRunSwitchesToLookups()
        => Assert.Equal("3:100|2:101,104|1:102|5:103", Shape(Mapper<Order>.MapAll(Sequence(3, 2, 1, 5, 2))));

    [Fact]
    public void TheSameKeyTwiceAtTheStartIsOneObject()
        => Assert.Equal("4:100,101,103|2:102", Shape(Mapper<Order>.MapAll(Sequence(4, 4, 2, 4))));

    [Fact]
    public void AShuffledThousandsOfRowsMatchAGroupBy()
    {
        Random random = new(42);
        int[] orders = [.. Enumerable.Range(0, 2000).Select(_ => random.Next(1, 301))];

        string expected = string.Join("|", orders
            .Select((order, i) => (Order: order, Line: 100 + i))
            .GroupBy(row => row.Order)
            .Select(group => $"{group.Key}:{string.Join(",", group.Select(row => row.Line))}"));

        Assert.Equal(expected, Shape(Mapper<Order>.MapAll(Sequence(orders))));
    }

    // ---- 3. NULLs ---------------------------------------------------------------------------

    [Fact]
    public void ARowWhoseRootKeyIsNullHoldsNoObject()
    {
        DataTable table = OrderTable((null, 1), (1, 2), (null, null), (1, null));

        Assert.Equal("1:2", Shape(Mapper<Order>.MapAll(table)));
    }

    [Fact]
    public void ALeftJoinWithoutAMatchGivesAnEmptyCollection()
    {
        List<Order> orders = Mapper<Order>.MapAll(OrderTable((1, null), (2, 5)));

        Assert.Equal("1:|2:5", Shape(orders));
        Assert.NotNull(orders[0].Lines);
    }

    [Fact]
    public void ACollectionThatIsNullUntilTheMapperMakesItIsEmptyWithoutAMatch()
    {
        List<LazyOrder> orders = Mapper<LazyOrder>.MapAll(OrderTable((1, null), (2, 5), (2, 6)));

        Assert.NotNull(orders[0].Lines);
        Assert.Empty(orders[0].Lines!);
        Assert.Equal([5, 6], orders[1].Lines!.Select(line => line.Id));
    }

    [Fact]
    public void AClassWithoutAKeyIsNotCollected()
    {
        // The element's key in the result is what makes a member a collection. Memo has none.
        DataTable table = Build(
            [("Id", typeof(int)), ("MemosText", typeof(string)), ("MemosStars", typeof(int))],
            Row(1, "a", null), Row(1, null, 3), Row(2, null, null));

        List<Folder> folders = Mapper<Folder>.MapAll(table);

        Assert.Equal([1, 1, 2], folders.Select(folder => folder.Id));
        Assert.All(folders, folder => Assert.Empty(folder.Memos));
    }

    // ---- 4. element shapes ------------------------------------------------------------------

    [Fact]
    public void APositionalRecordIsAnElement()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("EntriesId", typeof(int)), ("EntriesLabel", typeof(string))],
            Row(1, 5, "five"), Row(1, 6, "six"), Row(2, null, null));

        List<Binder> binders = Mapper<Binder>.MapAll(table);

        Assert.Equal([(5, "five"), (6, "six")], binders[0].Entries.Select(entry => (entry.Id, entry.Label)));
        Assert.Empty(binders[1].Entries);
    }

    [Fact]
    public void ARecordRootWithAnInitCollectionFolds()
    {
        List<Basket> baskets = Mapper<Basket>.MapAll(OrderTable((1, 10), (2, 12), (1, 11)));

        Assert.Equal([1, 2], baskets.Select(basket => basket.Id));
        Assert.Equal(["c1", "c2"], baskets.Select(basket => basket.Customer));
        Assert.Equal([10, 11], baskets[0].Lines.Select(line => line.Id));
        Assert.Equal([12], baskets[1].Lines.Select(line => line.Id));
    }

    [Fact]
    public void AnObjectInsideAnElementIsBuiltFromItsPrefixedColumns()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("DetailsId", typeof(int)), ("DetailsMakerName", typeof(string))],
            Row(1, 5, "Acme"), Row(1, 6, "Bolt"));

        Shelf shelf = Assert.Single(Mapper<Shelf>.MapAll(table));

        Assert.Equal(["Acme", "Bolt"], shelf.Details.Select(detail => detail.Maker!.Name));
    }

    [Fact]
    public void AnObjectBesideTheCollectionOnTheRootIsBuiltOnce()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("CustomerName", typeof(string)), ("LinesId", typeof(int)), ("LinesProduct", typeof(string))],
            Row(1, "Ada", 10, "nut"), Row(1, "Ada", 11, "bolt"), Row(2, "Bo", 12, "gear"));

        List<Sale> sales = Mapper<Sale>.MapAll(table);

        Assert.Equal(["Ada", "Bo"], sales.Select(sale => sale.Customer!.Name));
        Assert.Equal([10, 11], sales[0].Lines.Select(line => line.Id));
    }

    [Fact]
    public void ValuesInsideElementsAreConverted()
    {
        DataTable table = Build(
            [("Id", typeof(long)), ("PiecesId", typeof(long)), ("PiecesCount", typeof(long)), ("PiecesKind", typeof(string)), ("PiecesWeight", typeof(int))],
            Row(1L, 7L, 5L, "Big", null), Row(1L, 8L, 6L, "Small", 3));

        Pack pack = Assert.Single(Mapper<Pack>.MapAll(table));

        Assert.Equal((7, 5, Bulk.Big, (int?)null), (pack.Pieces[0].Id, pack.Pieces[0].Count, pack.Pieces[0].Kind, pack.Pieces[0].Weight));
        Assert.Equal((8, 6, Bulk.Small, (int?)3), (pack.Pieces[1].Id, pack.Pieces[1].Count, pack.Pieces[1].Kind, pack.Pieces[1].Weight));
    }

    // ---- 5. collection member types ---------------------------------------------------------

    private static List<Holder<T>> Hold<T>() => Mapper<Holder<T>>.MapAll(OrderTable((1, 10), (1, 11), (2, 12), (3, null)));

    private static string HeldShape<T>(List<Holder<T>> holders) where T : IEnumerable<Line>
        => string.Join("|", holders.Select(holder => $"{holder.Id}:{string.Join(",", holder.Lines!.Select(line => line.Id))}"));

    private const string Held = "1:10,11|2:12|3:";

    [Fact]
    public void ListLikeInterfacesGetAList()
    {
        List<Holder<List<Line>>> list = Hold<List<Line>>();
        List<Holder<IList<Line>>> ilist = Hold<IList<Line>>();
        List<Holder<ICollection<Line>>> icollection = Hold<ICollection<Line>>();
        List<Holder<IEnumerable<Line>>> ienumerable = Hold<IEnumerable<Line>>();
        List<Holder<IReadOnlyList<Line>>> readOnlyList = Hold<IReadOnlyList<Line>>();
        List<Holder<IReadOnlyCollection<Line>>> readOnlyCollection = Hold<IReadOnlyCollection<Line>>();

        Assert.Equal(Held, HeldShape(list));
        Assert.Equal(Held, HeldShape(ilist));
        Assert.Equal(Held, HeldShape(icollection));
        Assert.Equal(Held, HeldShape(ienumerable));
        Assert.Equal(Held, HeldShape(readOnlyList));
        Assert.Equal(Held, HeldShape(readOnlyCollection));

        Assert.All(ilist, holder => Assert.IsType<List<Line>>(holder.Lines));
        Assert.All(icollection, holder => Assert.IsType<List<Line>>(holder.Lines));
        Assert.All(ienumerable, holder => Assert.IsType<List<Line>>(holder.Lines));
        Assert.All(readOnlyList, holder => Assert.IsType<List<Line>>(holder.Lines));
        Assert.All(readOnlyCollection, holder => Assert.IsType<List<Line>>(holder.Lines));
    }

    [Fact]
    public void OtherCollectionClassesAreMadeAsThemselves()
    {
        List<Holder<HashSet<Line>>> set = Hold<HashSet<Line>>();
        List<Holder<Collection<Line>>> collection = Hold<Collection<Line>>();

        Assert.Equal(Held, HeldShape(set));
        Assert.Equal(Held, HeldShape(collection));
        Assert.All(set, holder => Assert.IsType<HashSet<Line>>(holder.Lines));
        Assert.All(collection, holder => Assert.IsType<Collection<Line>>(holder.Lines));
    }

    [Fact]
    public void AGetterOnlyCollectionTheConstructorFilledIsUsed()
    {
        List<FixedOrder> orders = Mapper<FixedOrder>.MapAll(OrderTable((1, 10), (1, 11), (2, null)));

        Assert.Equal(["10,11", ""], orders.Select(order => string.Join(",", order.Lines.Select(line => line.Id))));
    }

    [Fact]
    public void AnElementTheConstructorPutInIsKeptAndTheRowsAreAppended()
    {
        List<Seeded> orders = Mapper<Seeded>.MapAll(OrderTable((1, 10), (1, 11), (2, 12), (3, null)));

        Assert.Equal(
            "1:-1,10,11|2:-1,12|3:-1",
            string.Join("|", orders.Select(order => $"{order.Id}:{string.Join(",", order.Lines.Select(line => line.Id))}")));
    }

    [Fact]
    public void AnArrayMemberIsNotCollectedAndEveryRowIsAnObject()
    {
        List<Shipment> shipments = Mapper<Shipment>.MapAll(OrderTable((1, 10), (1, 11), (2, 12)));

        Assert.Equal([1, 1, 2], shipments.Select(shipment => shipment.Id));
        Assert.All(shipments, shipment => Assert.Empty(shipment.Lines));
    }

    [Fact]
    public void AnArrayMemberDoesNotStopAQueryOfThatClass()
    {
        List<Shipment> shipments = _connection.Query<Shipment>(Sorted);

        Assert.Equal([1, 1, 2, 3], shipments.Select(shipment => shipment.Id));
    }

    // ---- 6. naming --------------------------------------------------------------------------

    [Fact]
    public void ASourceNameOnTheCollectionMemberIsThePrefix()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("ItemsId", typeof(int)), ("ItemsProduct", typeof(string))],
            Row(1, 10, "nut"), Row(1, 11, "bolt"), Row(2, 12, "gear"));

        List<Chest> chests = Mapper<Chest>.MapAll(table);

        Assert.Equal([1, 2], chests.Select(chest => chest.Id));
        Assert.Equal(["nut", "bolt"], chests[0].Lines.Select(line => line.Product));
    }

    [Fact]
    public void UnderscoresAndCaseInColumnNamesDoNotMatter()
    {
        List<Order> orders = _connection.Query<Order>("""
            select o.Id, l.Id as lines_id, l.Product as LINES_PRODUCT
            from Orders o left join Lines l on l.OrderId = o.Id order by o.Id, l.Id
            """);

        Assert.Equal("1:10,11|2:12|3:", Shape(orders));
        Assert.Equal(["nut", "bolt"], orders[0].Lines.Select(line => line.Product));
    }

    // ---- 7. several collections -------------------------------------------------------------

    private static DataTable TillTable(params (int Till, int? Line, int? Payment)[] rows)
        => Build(
            [("Id", typeof(int)), ("LinesId", typeof(int)), ("LinesProduct", typeof(string)), ("PaymentsId", typeof(int)), ("PaymentsAmount", typeof(int))],
            [.. rows.Select(row => Row(row.Till, row.Line, row.Line is int l ? "p" + l : null, row.Payment, row.Payment is int p ? (object)(p * 10) : null))]);

    private static string TillShape(IEnumerable<Till> tills)
        => string.Join("|", tills.Select(till =>
            $"{till.Id}:{string.Join(",", till.Lines.Select(line => line.Id))}/{string.Join(",", till.Payments.Select(payment => payment.Id))}"));

    [Fact]
    public void TwoSiblingCollectionsFromACartesianQueryHoldEachElementOnce()
    {
        DataTable table = TillTable(
            (1, 10, 20), (1, 10, 21), (1, 11, 20), (1, 11, 21), (2, 12, null), (3, null, 22));

        List<Till> tills = Mapper<Till>.MapAll(table);

        Assert.Equal("1:10,11/20,21|2:12/|3:/22", TillShape(tills));
        Assert.Equal([200, 210], tills[0].Payments.Select(payment => payment.Amount));
    }

    [Fact]
    public void SiblingCollectionsFromShuffledRowsHoldEachElementOnce()
    {
        List<(int Till, int? Line, int? Payment)> rows = [];

        for (int till = 1; till <= 5; till++)
        {
            for (int line = 1; line <= 3; line++)
            {
                for (int payment = 1; payment <= 2; payment++)
                {
                    rows.Add((till, till * 10 + line, till * 100 + payment));
                }
            }
        }

        Random random = new(7);
        (int Till, int? Line, int? Payment)[] shuffled = [.. rows.OrderBy(_ => random.Next())];

        List<Till> tills = Mapper<Till>.MapAll(TillTable(shuffled));

        Assert.Equal([1, 2, 3, 4, 5], tills.Select(till => till.Id).Order());
        Assert.Equal(5, tills.Count);
        Assert.All(tills, till =>
        {
            Assert.Equal([1, 2, 3], till.Lines.Select(line => line.Id - till.Id * 10).Order());
            Assert.Equal([1, 2], till.Payments.Select(payment => payment.Id - till.Id * 100).Order());
        });
    }

    [Fact]
    public void ValuesForAClassWithoutAKeyBesideACollectionAreRefusedByName()
    {
        // Joined in beside the lines, the memos would repeat every line: better an error than wrong lists.
        DataTable table = Build(
            [("Id", typeof(int)), ("LinesId", typeof(int)), ("MemosText", typeof(string))],
            Row(1, 10, "a"), Row(1, 11, "a"));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Ledger>.MapAll(table));

        Assert.Contains("Ledger.Memos", error.Message);
        Assert.Contains("[Key]", error.Message);
    }

    private static DataTable ClientTable(params (string? Name, int? Order, int? Line, string? Product)[] rows)
        => Build(
            [("Name", typeof(string)), ("OrdersId", typeof(int)), ("OrdersLinesId", typeof(int)), ("OrdersLinesProduct", typeof(string))],
            [.. rows.Select(row => Row(row.Name, row.Order, row.Line, row.Product))]);

    private static string ClientShape(IEnumerable<Client> clients)
        => string.Join("/", clients.Select(client =>
            $"{client.Name}[{string.Join(";", client.Orders.Select(order => $"{order.Id}:{string.Join(",", order.Lines.Select(line => line.Id))}"))}]"));

    [Fact]
    public void ThreeLevelsFromShuffledRowsMatchNestedGroupBys()
    {
        List<(string? Name, int? Order, int? Line, string? Product)> rows = [];
        string[] names = ["a", "b", "c"];

        for (int c = 0; c < names.Length; c++)
        {
            for (int o = 1; o <= 3; o++)
            {
                for (int l = 1; l <= 3; l++)
                {
                    int order = (c + 1) * 10 + o;
                    rows.Add((names[c], order, order * 10 + l, "p"));
                }
            }
        }

        Random random = new(5);
        (string? Name, int? Order, int? Line, string? Product)[] shuffled = [.. rows.OrderBy(_ => random.Next())];

        string expected = string.Join("/", shuffled
            .GroupBy(row => row.Name)
            .Select(client => $"{client.Key}[{string.Join(";", client
                .GroupBy(row => row.Order)
                .Select(order => $"{order.Key}:{string.Join(",", order.Select(row => row.Line))}"))}]"));

        Assert.Equal(expected, ClientShape(Mapper<Client>.MapAll(ClientTable(shuffled))));
    }

    [Fact]
    public void TheSameLineIdUnderTwoOrdersGivesTwoInstances()
    {
        DataTable table = ClientTable(
            ("a", 10, 1, "x"), ("a", 11, 1, "y"), ("a", 10, 2, "z"));

        Client client = Assert.Single(Mapper<Client>.MapAll(table));

        Order first = client.Orders[0];
        Order second = client.Orders[1];
        Assert.Equal([10, 11], client.Orders.Select(order => order.Id));
        Assert.Equal([1, 2], first.Lines.Select(line => line.Id));
        Assert.Equal([1], second.Lines.Select(line => line.Id));
        Assert.NotSame(first.Lines[0], second.Lines[0]);
        Assert.Equal(("x", "y"), (first.Lines[0].Product, second.Lines[0].Product));
    }

    // ---- 8. entry points --------------------------------------------------------------------

    private const string Folded = "1:10,11|2:12|3:";

    [Fact]
    public void QueryFolds() => Assert.Equal(Folded, Shape(_connection.Query<Order>(Sorted)));

    [Fact]
    public async Task QueryAsyncFolds() => Assert.Equal(Folded, Shape(await _connection.QueryAsync<Order>(Sorted)));

    [Fact]
    public void QueryFirstHasAllItsLines()
    {
        Order first = _connection.QueryFirst<Order>(Sorted);
        Order? firstOrDefault = _connection.QueryFirstOrDefault<Order>(Sorted);

        Assert.Equal("1:10,11", Shape([first]));
        Assert.Equal("1:10,11", Shape([firstOrDefault!]));
    }

    [Fact]
    public void QueryFirstOfNoRowsThrowsAndTheOrDefaultGivesNull()
    {
        const string none = OrdersWithLines + " where o.Id = 99";

        Assert.Throws<InvalidOperationException>(() => _connection.QueryFirst<Order>(none));
        Assert.Null(_connection.QueryFirstOrDefault<Order>(none));
        Assert.Null(_connection.QuerySingleOrDefault<Order>(none));
        Assert.Throws<InvalidOperationException>(() => _connection.QuerySingle<Order>(none));
    }

    [Fact]
    public void QuerySingleNeedsOneParentNotOneRow()
    {
        const string one = OrdersWithLines + " where o.Id = 1";

        Assert.Equal("1:10,11", Shape([_connection.QuerySingle<Order>(one)]));
        Assert.Equal("1:10,11", Shape([_connection.QuerySingleOrDefault<Order>(one)!]));
        Assert.Throws<InvalidOperationException>(() => _connection.QuerySingle<Order>(Sorted));
        Assert.Throws<InvalidOperationException>(() => _connection.QuerySingleOrDefault<Order>(Sorted));
    }

    [Fact]
    public async Task TheAsyncFormsOfFirstAndSingleFoldToo()
    {
        const string one = OrdersWithLines + " where o.Id = 1";
        const string none = OrdersWithLines + " where o.Id = 99";

        Assert.Equal("1:10,11", Shape([await _connection.QueryFirstAsync<Order>(Sorted)]));
        Assert.Equal("1:10,11", Shape([(await _connection.QueryFirstOrDefaultAsync<Order>(Sorted))!]));
        Assert.Equal("1:10,11", Shape([await _connection.QuerySingleAsync<Order>(one)]));
        Assert.Equal("1:10,11", Shape([(await _connection.QuerySingleOrDefaultAsync<Order>(one))!]));
        Assert.Null(await _connection.QueryFirstOrDefaultAsync<Order>(none));
        Assert.Null(await _connection.QuerySingleOrDefaultAsync<Order>(none));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _connection.QueryFirstAsync<Order>(none));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _connection.QuerySingleAsync<Order>(Sorted));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _connection.QuerySingleOrDefaultAsync<Order>(Sorted));
    }

    [Fact]
    public void QueryMultipleFoldsTheResultsThatAreFolded()
    {
        const string sql = Sorted + "; select Id, Customer from Orders order by Id; select 1 as Id";

        using MultipleResults results = _connection.QueryMultiple(sql);

        Assert.Equal(Folded, Shape(results.Read<Order>()));

        List<Order> second = results.Read<Order>();
        Assert.Equal([1, 2, 3], second.Select(order => order.Id));
        Assert.All(second, order => Assert.Empty(order.Lines));
        Assert.Equal(1, results.ReadFirstOrDefault<int>());
    }

    [Fact]
    public async Task QueryMultipleReadAsyncFolds()
    {
        const string sql = Sorted + "; select Id, Customer from Orders order by Id";

        await using MultipleResults results = await _connection.QueryMultipleAsync(sql);

        Assert.Equal(Folded, Shape(await results.ReadAsync<Order>()));
        Assert.Equal(3, (await results.ReadAsync<Order>()).Count);
    }

    [Fact]
    public void QueryMultipleReadFirstOrDefaultGivesTheFirstParentWithAllItsRowsAndMovesOn()
    {
        const string sql = Sorted + "; select Id, Customer from Orders order by Id desc";

        using MultipleResults results = _connection.QueryMultiple(sql);

        Order? first = results.ReadFirstOrDefault<Order>();
        List<Order> second = results.Read<Order>();

        Assert.Equal("1:10,11", Shape([first!]));
        Assert.Equal([3, 2, 1], second.Select(order => order.Id));
    }

    [Fact]
    public void QueryUnbufferedCannotFold()
        => Assert.Throws<NotSupportedException>(() => _connection.QueryUnbuffered<Order>(Sorted).ToList());

    [Fact]
    public async Task QueryUnbufferedAsyncCannotFold()
        => await Assert.ThrowsAsync<NotSupportedException>(async () =>
        {
            await foreach (Order order in _connection.QueryUnbufferedAsync<Order>(Sorted))
            {
                Assert.NotNull(order);
            }
        });

    [Fact]
    public void MapAllFoldsTheRowsOfAReaderWhateverItIsDeclaredAs()
    {
        using (SqliteDataReader reader = Read(Sorted))
        {
            Assert.Equal(Folded, Shape(Mapper<Order>.MapAll(reader)));
        }

        using (DbDataReader reader = Read(Sorted))
        {
            Assert.Equal(Folded, Shape(Mapper<Order>.MapAll(reader)));
        }

        using (IDataReader reader = Read(Sorted))
        {
            Assert.Equal(Folded, Shape(Mapper<Order>.MapAll(reader)));
        }
    }

    [Fact]
    public async Task MapAllAsyncFoldsTheRowsOfAReader()
    {
        using SqliteDataReader reader = Read(Sorted);

        Assert.Equal(Folded, Shape(await Mapper<Order>.MapAllAsync(reader)));
    }

    [Fact]
    public void MapAllFoldsATableItsRowsAListOfRowsAndAnArrayOfRows()
    {
        DataTable table = new();
        using (SqliteDataReader reader = Read(Sorted))
        {
            table.Load(reader);
        }

        Assert.Equal(Folded, Shape(Mapper<Order>.MapAll(table)));
        Assert.Equal(Folded, Shape(Mapper<Order>.MapAll(table.Rows)));
        Assert.Equal(Folded, Shape(Mapper<Order>.MapAll(table.Rows.Cast<DataRow>().ToList())));
        Assert.Equal(Folded, Shape(Mapper<Order>.MapAll(table.Rows.Cast<DataRow>().ToArray())));
    }

    [Fact]
    public void RowsOfSeveralTablesAreNotFoldedTogether()
    {
        DataTable first = OrderTable((1, 10));
        DataTable second = OrderTable((1, 11));

        List<Order> orders = Mapper<Order>.MapAll(new List<DataRow> { first.Rows[0], second.Rows[0] });

        Assert.Equal("1:10|1:11", Shape(orders));
    }

    [Fact]
    public void OneRowOfAReaderGivesTheParentWithTheOneLineItHolds()
    {
        using SqliteDataReader reader = Read(Sorted);
        Assert.True(reader.Read());
        Assert.True(reader.Read());

        Order order = Mapper<Order>.Map(reader);

        Assert.Equal("1:11", Shape([order]));
    }

    [Fact]
    public void OneRowOfATableGivesTheParentWithItsOwnLineOrNone()
    {
        DataTable table = OrderTable((1, 10), (1, 11), (3, null));

        Assert.Equal("1:11", Shape([Mapper<Order>.Map(table.Rows[1])]));
        Assert.Equal("3:", Shape([Mapper<Order>.Map(table.Rows[2])]));
    }

    [Fact]
    public void ADelegateForAReaderMapsOneRowAtATime()
    {
        using SqliteDataReader reader = Read(Sorted);
        Func<SqliteDataReader, Order> map = Mapper<Order>.For(reader);
        List<Order> orders = [];

        while (reader.Read())
        {
            orders.Add(map(reader));
        }

        Assert.Equal("1:10|1:11|2:12|3:", Shape(orders));
    }

    [Fact]
    public void MultiMapPartsStillComeOnePerRow()
    {
        const string sql = """
            select o.Id, o.Customer, l.Id, l.Product, l.Quantity
            from Orders o join Lines l on l.OrderId = o.Id order by l.Id
            """;

        var rows = _connection.Query<Order, Line, (int Order, int Line, int Collected)>(
            sql, (order, line) => (order.Id, line!.Id, order.Lines.Count), splitOn: "Id");

        Assert.Equal([(1, 10, 0), (1, 11, 0), (2, 12, 0)], rows);
    }

    // ---- 9. no regression -------------------------------------------------------------------

    [Fact]
    public void WithoutPrefixedColumnsEveryRowIsAnObject()
    {
        const string sql = "select o.Id, o.Customer from Orders o join Lines l on l.OrderId = o.Id order by o.Id, l.Id";

        List<Order> orders = _connection.Query<Order>(sql);
        Order first = _connection.QueryFirst<Order>(sql);

        Assert.Equal([1, 1, 2], orders.Select(order => order.Id));
        Assert.All(orders, order => Assert.Empty(order.Lines));
        Assert.Equal((1, "Ada"), (first.Id, first.Customer));
        Assert.Empty(first.Lines);
    }

    [Fact]
    public void AStructIsNotFolded()
    {
        List<Sack> sacks = _connection.Query<Sack>(Sorted);

        Assert.Equal([1, 1, 2, 3], sacks.Select(sack => sack.Id));
        Assert.All(sacks, sack => Assert.Null(sack.Lines));
    }

    [Fact]
    public void DictionariesAndDynamicRowsAreOnePerRow()
    {
        List<Dictionary<string, object?>> dictionaries = _connection.Query<Dictionary<string, object?>>(Sorted);
        List<dynamic> loose = _connection.Query<dynamic>(Sorted);

        Assert.Equal(4, dictionaries.Count);
        Assert.Equal(10L, dictionaries[0]["LinesId"]);
        Assert.Null(dictionaries[3]["LinesId"]);
        Assert.Equal(4, loose.Count);
        Assert.Equal(11L, (long)loose[1].LinesId);
    }

    [Fact]
    public void FillingAnExistingObjectLeavesItsCollectionAlone()
    {
        DataTable table = OrderTable((1, 10), (1, 11));
        Line seeded = new() { Id = 99 };
        List<Line> before = [seeded];
        Order existing = new() { Id = -1, Lines = before };

        Order returned = Mapper<Order>.Map(table.Rows[0], existing);

        Assert.Same(existing, returned);
        Assert.Equal((1, "c1"), (existing.Id, existing.Customer));
        Assert.Same(before, existing.Lines);
        Assert.Same(seeded, Assert.Single(existing.Lines));
    }

    // ---- 10. failures -----------------------------------------------------------------------

    [Fact]
    public void ATextThatIsNotANumberInAnElementColumnNamesTheColumnAndTheMember()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("LinesId", typeof(int)), ("LinesQuantity", typeof(string))],
            Row(1, 10, "many"));

        DataException error = Assert.Throws<DataException>(() => Mapper<Order>.MapAll(table));

        Assert.Contains("LinesQuantity", error.Message);
        Assert.Contains("Line.Quantity", error.Message);
    }

    [Fact]
    public void TheSameFailureFromAQueryNamesTheColumnAndTheMember()
    {
        DataException error = Assert.Throws<DataException>(() => _connection.Query<Order>(
            "select 1 as Id, 10 as LinesId, 'many' as LinesQuantity"));

        Assert.Contains("LinesQuantity", error.Message);
        Assert.Contains("Line.Quantity", error.Message);
    }

    [Fact]
    public void AClassThatCollectsButHasNoKeyInTheResultIsRefused()
    {
        InvalidOperationException noKeyColumn = Assert.Throws<InvalidOperationException>(() => _connection.Query<Order>(
            "select o.Customer, l.Id as LinesId from Orders o join Lines l on l.OrderId = o.Id"));
        InvalidOperationException noKeyMember = Assert.Throws<InvalidOperationException>(() => _connection.Query<NoKeyAtAll>(
            "select o.Customer, l.Id as LinesId from Orders o join Lines l on l.OrderId = o.Id"));

        Assert.Contains("include Id", noKeyColumn.Message);
        Assert.Contains("Order.Lines", noKeyColumn.Message);
        Assert.Contains("[Key]", noKeyMember.Message);
        Assert.Contains("NoKeyAtAll.Lines", noKeyMember.Message);
    }

    // ---- Taken columns, constructors, keys by name, depth, untyped sequences.

    private sealed class Totalled
    {
        public string? OrderNo { get; set; }

        public decimal LinesTotal { get; set; }

        public List<TotalLine> Lines { get; set; } = [];
    }

    private sealed class TotalLine
    {
        public decimal Total { get; set; }
    }

    [Fact]
    public void AColumnThatAMemberOfTheParentTakesDoesNotMakeACollection()
    {
        DataTable table = Build([("OrderNo", typeof(string)), ("LinesTotal", typeof(decimal))], ["A1", 12.5m], ["A2", 3m]);

        List<Totalled> mapped = Mapper<Totalled>.MapAll(table);

        Assert.Equal([("A1", 12.5m), ("A2", 3m)], mapped.Select(item => (item.OrderNo!, item.LinesTotal)));
        Assert.All(mapped, item => Assert.Empty(item.Lines));
    }

    private sealed record Consignment(int Id, string? Carrier, List<Pallet> Pallets);

    private sealed record Pallet([property: Key] int Number, string? Content, List<Label> Labels);

    private sealed record Label(int Id, string? Text);

    private sealed record Stamp([property: Key] int Number, string? Ink);

    private sealed class Letter
    {
        public int Id { get; set; }

        public List<Stamp> Stamps { get; set; } = [];

        public List<Label> Labels { get; set; } = [];
    }

    [Fact]
    public void ARecordWhoseConstructorTakesTheCollectionIsBuiltAndThenFilled()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("Carrier", typeof(string)), ("PalletsNumber", typeof(int)), ("PalletsContent", typeof(string)),
             ("PalletsLabelsId", typeof(int)), ("PalletsLabelsText", typeof(string))],
            [1, "Post", 7, "books", 70, "fragile"],
            [1, "Post", 7, "books", 71, "heavy"],
            [1, "Post", 8, "tea", null, null],
            [2, "Rail", null, null, null, null]);

        List<Consignment> consignments = Mapper<Consignment>.MapAll(table);

        Assert.Equal([1, 2], consignments.Select(consignment => consignment.Id));
        Assert.Equal([(7, "books"), (8, "tea")], consignments[0].Pallets.Select(pallet => (pallet.Number, pallet.Content!)));
        Assert.Equal(["fragile", "heavy"], consignments[0].Pallets[0].Labels.Select(label => label.Text));
        Assert.Empty(consignments[0].Pallets[1].Labels);
        Assert.Empty(consignments[1].Pallets);
    }

    [Fact]
    public void AKeyMarkedOnThePropertyOfAPositionalRecordIsFound()
    {
        DataTable table = Build(
            [("Id", typeof(int)), ("StampsNumber", typeof(int)), ("StampsInk", typeof(string)), ("LabelsId", typeof(int)), ("LabelsText", typeof(string))],
            [1, 5, "red", 50, "a"],
            [1, 5, "red", 51, "b"],
            [1, 6, "blue", 50, "a"],
            [1, 6, "blue", 51, "b"]);

        Letter letter = Assert.Single(Mapper<Letter>.MapAll(table));

        Assert.Equal([5, 6], letter.Stamps.Select(stamp => stamp.Number));
        Assert.Equal([50, 51], letter.Labels.Select(label => label.Id));
    }

    private sealed class Versioned
    {
        [Key]
        public byte[]? Version { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    [Fact]
    public void AKeyThatCannotBeComparedIsNamedAsSuch()
    {
        DataTable table = Build([("Version", typeof(byte[])), ("LinesId", typeof(int))], [new byte[] { 1 }, 10]);

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Versioned>.MapAll(table));

        Assert.Contains("Version", error.Message);
        Assert.Contains("Byte[]", error.Message);
        Assert.DoesNotContain("[Key]", error.Message);
    }

    private sealed class Envelope<T>
    {
        public int EnvelopeId { get; set; }

        public List<T> Items { get; set; } = [];
    }

    [Fact]
    public void AGenericClassIsKeyedByItsNameWithoutTheArity()
    {
        DataTable table = Build([("EnvelopeId", typeof(int)), ("ItemsId", typeof(int))], [1, 10], [1, 11], [2, 12]);

        List<Envelope<Line>> envelopes = Mapper<Envelope<Line>>.MapAll(table);

        Assert.Equal([(1, 2), (2, 1)], envelopes.Select(envelope => (envelope.EnvelopeId, envelope.Items.Count)));
    }

    private sealed class Smith
    {
        public string? Name { get; set; }
    }

    private sealed class Present
    {
        public Smith? Smith { get; set; }
    }

    private sealed class Hamper
    {
        public int Id { get; set; }

        public List<Present> Presents { get; set; } = [];
    }

    [Fact]
    public void ColumnsThatOnlyStartWithTheMembersNameDoNotMakeACollection()
    {
        DataTable table = Build([("Id", typeof(int)), ("PresentsSmithName", typeof(string))], [1, "Ada"], [1, "Bo"]);

        List<Hamper> hampers = Mapper<Hamper>.MapAll(table);

        Assert.Equal(2, hampers.Count);
        Assert.All(hampers, hamper => Assert.Empty(hamper.Presents));
    }

    private sealed class Node
    {
        public int Id { get; set; }

        public List<Node> Children { get; set; } = [];
    }

    [Fact]
    public void ACollectionDeeperThanIsReadIsRefusedAndNotLeftEmpty()
    {
        DataTable three = Build(
            [("Id", typeof(int)), ("ChildrenId", typeof(int)), ("ChildrenChildrenId", typeof(int)), ("ChildrenChildrenChildrenId", typeof(int))],
            [1, 2, 3, 4], [1, 2, 3, 5]);
        DataTable four = Build(
            [("Id", typeof(int)), ("ChildrenId", typeof(int)), ("ChildrenChildrenId", typeof(int)), ("ChildrenChildrenChildrenId", typeof(int)),
             ("ChildrenChildrenChildrenChildrenId", typeof(int))],
            [1, 2, 3, 4, 5]);

        Node root = Assert.Single(Mapper<Node>.MapAll(three));
        Assert.Equal([4, 5], root.Children[0].Children[0].Children.Select(node => node.Id));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Node>.MapAll(four));
        Assert.Contains("Node.Children", error.Message);
        Assert.Contains("deep", error.Message);
    }

    [Fact]
    public void RowsInASequenceThatDoesNotSayWhatItHoldsAreFoldedToo()
    {
        DataTable table = OrderTable((1, 10), (1, 11), (2, 12));
        System.Collections.ArrayList list = new(table.Rows);
        System.Collections.IEnumerable untyped = table.Rows;

        Assert.Equal([2, 1], Mapper<Order>.MapAll(list).Select(order => order.Lines.Count));
        Assert.Equal([2, 1], Mapper<Order>.MapAll(untyped).Select(order => order.Lines.Count));
        Assert.Equal([2, 1], Mapper<Order>.MapAll((object)table.Rows.Cast<DataRow>().ToList()).Select(order => order.Lines.Count));
    }
}
