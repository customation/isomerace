using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Linq.Expressions;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// Lists of flat objects and lists of dictionaries folded like the rows of a
/// join, and the ordinary object and dictionary mappings that must stay as
/// they were. Every pair that is configured uses classes no other test uses:
/// Configure is static per pair.
/// </summary>
public sealed class FoldSourcesTests
{
    // ---- models: targets --------------------------------------------------------------------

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

    private sealed class Tag
    {
        public int Id { get; set; }

        public string? Text { get; set; }
    }

    private sealed class Mark
    {
        public int Id { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Note
    {
        public string? Text { get; set; }

        public int? Size { get; set; }
    }

    private sealed class Memo
    {
        public int Id { get; set; }

        public List<Note> Notes { get; set; } = [];
    }

    private sealed class Group
    {
        [Key]
        public string? Code { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Shelf
    {
        [Key]
        public string? Aisle { get; set; }

        [Key]
        public int Bay { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Basket
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];

        public List<Tag> Tags { get; set; } = [];
    }

    private sealed class Shopper
    {
        [Key]
        public string? Name { get; set; }

        public List<Purchase> Purchases { get; set; } = [];
    }

    private sealed class Purchase
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed record OrderRec(int Id, string? Customer, List<Line> Lines);

    private sealed class OrderRo
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; } = [];
    }

    private sealed class Mixed
    {
        public int Id { get; set; }

        public HashSet<Tag> Tags { get; set; } = null!;

        public IList<Line> Lines { get; set; } = null!;

        public IEnumerable<Mark> Marks { get; set; } = null!;
    }

    private sealed class Invoice
    {
        public int Id { get; set; }

        public string? CustomerName { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private enum SeatKind
    {
        Aisle,
        Window,
    }

    private sealed class Ticket
    {
        public long Id { get; set; }

        public List<Seat> Seats { get; set; } = [];
    }

    private sealed class Seat
    {
        public long Id { get; set; }

        public SeatKind Kind { get; set; }
    }

    private sealed class NoKeyOrder
    {
        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class Crate
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];

        public List<Note> Notes { get; set; } = [];
    }

    // ---- models: sources --------------------------------------------------------------------

    private sealed record FlatRow(int Id, string? Customer, int? LinesId, string? LinesProduct, int? LinesQuantity);

    private sealed class FlatClass
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public int? LinesId { get; set; }

        public string? LinesProduct { get; set; }
    }

    private readonly record struct FlatRecordStruct(int Id, string? Customer, int? LinesId, string? LinesProduct);

    private struct FlatStruct
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public int? LinesId { get; set; }

        public string? LinesProduct { get; set; }
    }

    private sealed record FlatInts(int Id, int LinesId, string? LinesProduct);

    private sealed record NoteRow(int Id, string? NotesText, int? NotesSize);

    private sealed record GroupRow(string? Code, int? LinesId);

    private sealed record ShelfRow(string? Aisle, int Bay, int? LinesId, string? LinesProduct);

    private sealed record BasketRow(int Id, int? LinesId, string? LinesProduct, int? TagsId, string? TagsText);

    private sealed record ShopperRow(string? Name, int? PurchasesId, int? PurchasesLinesId, string? PurchasesLinesProduct);

    private sealed record MixedRow(int Id, int? LinesId, string? LinesProduct, int? TagsId, string? TagsText, int? MarksId, string? MarksLabel);

    private sealed class SrcCustomer
    {
        public string? Name { get; set; }
    }

    private sealed class FlatWithCustomer
    {
        public int Id { get; set; }

        public SrcCustomer? Customer { get; set; }

        public int? LinesId { get; set; }

        public string? LinesProduct { get; set; }
    }

    private sealed record TicketRow(int Id, int? SeatsId, string? SeatsKind);

    private sealed record NoIdRow(string? Customer, int? LinesId);

    private sealed record CrateRow(int Id, int? LinesId, string? NotesText);

    // ---- helpers ----------------------------------------------------------------------------

    private static FlatRow[] Sample() =>
    [
        new(1, "Ada", 10, "nut", 4),
        new(2, "Bo", 12, "gear", 1),
        new(1, "Ada", 11, "bolt", 2),
        new(3, "Cy", null, null, null),
    ];

    private static readonly (int Id, string? Customer, int? LinesId, string? LinesProduct)[] Raw =
    [
        (1, "Ada", 10, "nut"),
        (2, "Bo", 12, "gear"),
        (1, "Ada", 11, "bolt"),
        (3, "Cy", null, null),
    ];

    private static IEnumerable<int> LineIds(Order order) => order.Lines.Select(line => line.Id);

    private static void AssertSample(List<Order> orders)
    {
        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal(["Ada", "Bo", "Cy"], orders.Select(order => order.Customer));
        Assert.Equal([10, 11], LineIds(orders[0]));
        Assert.Equal(["nut", "bolt"], orders[0].Lines.Select(line => line.Product));
        Assert.Equal([12], LineIds(orders[1]));
        Assert.Empty(orders[2].Lines);
    }

    private static Dictionary<string, object?> Row(params (string Key, object? Value)[] values)
        => values.ToDictionary(pair => pair.Key, pair => pair.Value);

    private static List<Dictionary<string, object?>> SampleDictionaries() =>
    [
        Row(("Id", 1), ("Customer", "Ada"), ("LinesId", 10), ("LinesProduct", "nut")),
        Row(("Id", 2), ("Customer", "Bo"), ("LinesId", 12), ("LinesProduct", "gear")),
        Row(("Id", 1), ("Customer", "Ada"), ("LinesId", 11), ("LinesProduct", "bolt")),
        Row(("Id", 3), ("Customer", "Cy"), ("LinesId", null), ("LinesProduct", null)),
    ];

    private static IEnumerable<FlatRow> Stream()
    {
        foreach (FlatRow row in Sample())
        {
            yield return row;
        }
    }

    // ==== A. Flat objects ===================================================================

    [Fact]
    public void ARecordSourceIsFoldedIntoOrdersWithLines() => AssertSample(Mapper<Order>.MapAll(Sample()));

    [Fact]
    public void AClassSourceIsFoldedIntoOrdersWithLines()
    {
        List<FlatClass> rows =
        [
            .. Raw.Select(raw => new FlatClass { Id = raw.Id, Customer = raw.Customer, LinesId = raw.LinesId, LinesProduct = raw.LinesProduct }),
        ];

        AssertSample(Mapper<Order>.MapAll(rows));
    }

    [Fact]
    public void ARecordStructSourceIsFoldedIntoOrdersWithLines()
    {
        List<FlatRecordStruct> rows = [.. Raw.Select(raw => new FlatRecordStruct(raw.Id, raw.Customer, raw.LinesId, raw.LinesProduct))];

        AssertSample(Mapper<Order>.MapAll(rows));
        AssertSample(Mapper<FlatRecordStruct, Order>.MapAll(rows));
    }

    [Fact]
    public void AStructSourceIsFoldedIntoOrdersWithLines()
    {
        FlatStruct[] rows =
        [
            .. Raw.Select(raw => new FlatStruct { Id = raw.Id, Customer = raw.Customer, LinesId = raw.LinesId, LinesProduct = raw.LinesProduct }),
        ];

        AssertSample(Mapper<Order>.MapAll(rows));

        Order one = Mapper<Order>.Map(rows[0]);
        Assert.Equal(1, one.Id);
        Assert.Equal([10], LineIds(one));
    }

    [Fact]
    public void AnElementWhoseKeyIsNullIsAbsentWhateverElseTheRowHolds()
    {
        List<Order> orders = Mapper<Order>.MapAll(new[]
        {
            new FlatRow(1, "Ada", null, "ghost", 5),
            new FlatRow(1, "Ada", 10, "nut", 4),
        });

        Assert.Single(orders);
        Assert.Equal([10], LineIds(orders[0]));
    }

    [Fact]
    public void AnElementWhoseKeyCannotBeNullIsThereInEveryRow()
    {
        List<Order> orders = Mapper<Order>.MapAll(new FlatInts[]
        {
            new(1, 0, "zero"),
            new(1, 5, "five"),
            new(2, 0, "again"),
        });

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal([0, 5], LineIds(orders[0]));
        Assert.Equal([0], LineIds(orders[1]));
        Assert.Equal("again", orders[1].Lines[0].Product);
    }

    [Fact]
    public void AClassWithoutAKeyIsNotCollectedFromObjects()
    {
        // The element's key in the source is what makes a member a collection. Note has none.
        List<Memo> memos = Mapper<Memo>.MapAll(new NoteRow[] { new(1, "a", null), new(1, null, 3), new(2, null, null) });

        Assert.Equal([1, 1, 2], memos.Select(memo => memo.Id));
        Assert.All(memos, memo => Assert.Empty(memo.Notes));
    }

    [Fact]
    public void ACompositeKeyTellsParentsApartByAllItsParts()
    {
        List<Shelf> shelves = Mapper<Shelf>.MapAll(new ShelfRow[]
        {
            new("A", 1, 10, "nut"),
            new("A", 2, 11, "bolt"),
            new("A", 1, 12, "gear"),
            new("B", 1, 13, "cog"),
        });

        Assert.Equal([("A", 1), ("A", 2), ("B", 1)], shelves.Select(shelf => (shelf.Aisle, shelf.Bay)));
        Assert.Equal([10, 12], shelves[0].Lines.Select(line => line.Id));
        Assert.Equal([11], shelves[1].Lines.Select(line => line.Id));
        Assert.Equal([13], shelves[2].Lines.Select(line => line.Id));
    }

    [Fact]
    public void AStringKeyThatIsNullSkipsTheItem()
    {
        List<Group> groups = Mapper<Group>.MapAll(new GroupRow[]
        {
            new("a", 10),
            new(null, 11),
            new("b", 12),
            new("a", 13),
        });

        Assert.Equal(["a", "b"], groups.Select(group => group.Code));
        Assert.Equal([10, 13], groups[0].Lines.Select(line => line.Id));
        Assert.Equal([12], groups[1].Lines.Select(line => line.Id));
    }

    [Fact]
    public void NullItemsInTheListArePassedOver()
    {
        FlatRow[] rows = Sample();
        List<FlatRow?> list = [null, rows[0], null, rows[1], rows[2], rows[3], null];

        AssertSample(Mapper<Order>.MapAll(list));
        AssertSample(Mapper<FlatRow, Order>.MapAll(list!));
    }

    [Fact]
    public void RowsOfOneOrderNeedNotComeTogether()
    {
        List<Order> orders = Mapper<Order>.MapAll(new FlatRow[]
        {
            new(1, "Ada", 10, "a", 1),
            new(2, "Bo", 20, "b", 1),
            new(1, "Ada", 11, "c", 1),
        });

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal([10, 11], LineIds(orders[0]));
        Assert.Equal([20], LineIds(orders[1]));
    }

    [Fact]
    public void KeysThatRiseAndThenFallAreStillOneOrderEach()
    {
        List<Order> orders = Mapper<Order>.MapAll(new FlatRow[]
        {
            new(1, "a", 100, "p", 1),
            new(2, "b", 200, "p", 1),
            new(3, "c", 300, "p", 1),
            new(2, "b", 201, "p", 1),
            new(1, "a", 101, "p", 1),
            new(4, "d", 400, "p", 1),
            new(3, "c", 301, "p", 1),
        });

        Assert.Equal([1, 2, 3, 4], orders.Select(order => order.Id));
        Assert.Equal([100, 101], LineIds(orders[0]));
        Assert.Equal([200, 201], LineIds(orders[1]));
        Assert.Equal([300, 301], LineIds(orders[2]));
        Assert.Equal([400], LineIds(orders[3]));
    }

    [Fact]
    public void TwoSiblingCollectionsGiveEachElementOnceWhateverTheRowsRepeat()
    {
        List<Basket> baskets = Mapper<Basket>.MapAll(new BasketRow[]
        {
            new(1, 10, "nut", 1, "vip"),
            new(1, 10, "nut", 2, "eu"),
            new(1, 11, "bolt", 1, "vip"),
            new(1, 11, "bolt", 2, "eu"),
            new(2, 12, "gear", null, null),
            new(3, null, null, 3, "new"),
        });

        Assert.Equal([1, 2, 3], baskets.Select(basket => basket.Id));
        Assert.Equal([10, 11], baskets[0].Lines.Select(line => line.Id));
        Assert.Equal([1, 2], baskets[0].Tags.Select(tag => tag.Id));
        Assert.Equal([12], baskets[1].Lines.Select(line => line.Id));
        Assert.Empty(baskets[1].Tags);
        Assert.Empty(baskets[2].Lines);
        Assert.Equal([3], baskets[2].Tags.Select(tag => tag.Id));
    }

    [Fact]
    public void CollectionsThreeLevelsDeepAreFolded()
    {
        List<Shopper> shoppers = Mapper<Shopper>.MapAll(new ShopperRow[]
        {
            new("Ada", 1, 10, "nut"),
            new("Ada", 1, 11, "bolt"),
            new("Ada", 2, 12, "gear"),
            new("Bo", null, null, null),
            new("Cy", 5, null, null),
        });

        Assert.Equal(["Ada", "Bo", "Cy"], shoppers.Select(shopper => shopper.Name));

        Shopper ada = shoppers[0];
        Assert.Equal([1, 2], ada.Purchases.Select(purchase => purchase.Id));
        Assert.Equal([10, 11], ada.Purchases[0].Lines.Select(line => line.Id));
        Assert.Equal(["nut", "bolt"], ada.Purchases[0].Lines.Select(line => line.Product));
        Assert.Equal([12], ada.Purchases[1].Lines.Select(line => line.Id));

        Assert.Empty(shoppers[1].Purchases);

        Assert.Equal([5], shoppers[2].Purchases.Select(purchase => purchase.Id));
        Assert.Empty(shoppers[2].Purchases[0].Lines);
    }

    [Fact]
    public void ARecordTargetWhoseConstructorTakesTheCollectionIsFilled()
    {
        List<OrderRec> orders = Mapper<OrderRec>.MapAll(Sample());

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal(["Ada", "Bo", "Cy"], orders.Select(order => order.Customer));
        Assert.Equal([10, 11], orders[0].Lines.Select(line => line.Id));
        Assert.Equal([12], orders[1].Lines.Select(line => line.Id));
        Assert.Empty(orders[2].Lines);
    }

    [Fact]
    public void AGetterOnlyCollectionIsFilledInPlace()
    {
        List<OrderRo> orders = Mapper<OrderRo>.MapAll(Sample());

        Assert.Equal([1, 2, 3], orders.Select(order => order.Id));
        Assert.Equal([10, 11], orders[0].Lines.Select(line => line.Id));
        Assert.Equal([12], orders[1].Lines.Select(line => line.Id));
        Assert.Empty(orders[2].Lines);
    }

    [Fact]
    public void SetsAndInterfaceCollectionTypesAreFilled()
    {
        List<Mixed> list = Mapper<Mixed>.MapAll(new MixedRow[]
        {
            new(1, 10, "nut", 1, "vip", 5, "x"),
            new(1, 11, "bolt", 1, "vip", 5, "x"),
            new(2, null, null, 2, "eu", null, null),
        });

        Assert.Equal([1, 2], list.Select(mixed => mixed.Id));
        Assert.IsAssignableFrom<HashSet<Tag>>(list[0].Tags);
        Assert.Equal([10, 11], list[0].Lines.Select(line => line.Id));
        Assert.Equal([1], list[0].Tags.Select(tag => tag.Id));
        Assert.Equal([5], list[0].Marks.Select(mark => mark.Id));
        Assert.Empty(list[1].Lines);
        Assert.Equal([2], list[1].Tags.Select(tag => tag.Id));
        Assert.Empty(list[1].Marks);
    }

    [Fact]
    public void AValueReachedByFlatteningStillFillsItsMemberBesideACollection()
    {
        List<Invoice> invoices = Mapper<Invoice>.MapAll(new FlatWithCustomer[]
        {
            new() { Id = 1, Customer = new SrcCustomer { Name = "Ada" }, LinesId = 10, LinesProduct = "nut" },
            new() { Id = 2, Customer = null, LinesId = 12, LinesProduct = "gear" },
            new() { Id = 1, Customer = new SrcCustomer { Name = "Ada" }, LinesId = 11, LinesProduct = "bolt" },
        });

        Assert.Equal([1, 2], invoices.Select(invoice => invoice.Id));
        Assert.Equal(["Ada", null], invoices.Select(invoice => invoice.CustomerName));
        Assert.Equal([10, 11], invoices[0].Lines.Select(line => line.Id));
        Assert.Equal([12], invoices[1].Lines.Select(line => line.Id));
    }

    [Fact]
    public void ValuesAreConvertedToTheTypesOfTheirMembers()
    {
        List<Ticket> tickets = Mapper<Ticket>.MapAll(new TicketRow[]
        {
            new(1, 5, "Window"),
            new(1, 6, "Aisle"),
            new(2, null, null),
        });

        Assert.Equal([1L, 2L], tickets.Select(ticket => ticket.Id));
        Assert.Equal([(5L, SeatKind.Window), (6L, SeatKind.Aisle)], tickets[0].Seats.Select(seat => (seat.Id, seat.Kind)));
        Assert.Empty(tickets[1].Seats);
    }

    [Fact]
    public void EveryWayOfHandingOverTheItemsFoldsWhereTheElementTypeIsKnown()
    {
        FlatRow[] array = Sample();

        AssertSample(Mapper<Order>.MapAll(array));
        AssertSample(Mapper<Order>.MapAll(array.ToList()));
        AssertSample(Mapper<Order>.MapAll(Stream()));
        AssertSample(Mapper<Order>.MapAll(array.Where(row => row.Id > 0)));
        AssertSample(Mapper<FlatRow, Order>.MapAll(array));
        AssertSample(Mapper<FlatRow, Order>.MapAll(Stream()));
        AssertSample(Mapper<Order>.MapAll(new LinkedList<FlatRow>(array)));
    }

    [Fact]
    public void AListDeclaredAsObjectIsLookedAtForWhatItReallyIs()
    {
        object boxed = Sample().ToList();

        AssertSample(Mapper<Order>.MapAll(boxed));
    }

    [Fact]
    public void ASequenceDeclaredAsOfObjectsIsMappedItemByItemAndNotFolded()
    {
        // Mapper<object, Order> has no method of its own: each item is mapped as the class it is, alone.
        IEnumerable<object> sequence = Sample();
        List<Order> orders = Mapper<Order>.MapAll(sequence);

        Assert.Equal([1, 2, 1, 3], orders.Select(order => order.Id));
        Assert.Equal([1, 1, 1, 0], orders.Select(order => order.Lines.Count));

        List<object> objects = [.. Sample()];
        Assert.Equal([1, 2, 1, 3], Mapper<Order>.MapAll(objects).Select(order => order.Id));
    }

    [Fact]
    public void ASequenceThatDoesNotSayWhatItHoldsIsMappedItemByItemAndNotFolded()
    {
        ArrayList list = new(Sample());

        List<Order> orders = Mapper<Order>.MapAll(list);

        Assert.Equal([1, 2, 1, 3], orders.Select(order => order.Id));
        Assert.Equal([1, 1, 1, 0], orders.Select(order => order.Lines.Count));
    }

    [Fact]
    public void OneFlatObjectOnItsOwnGivesTheParentWithTheOneElementItHolds()
    {
        FlatRow[] rows = Sample();

        Order order = Mapper<Order>.Map(rows[0]);
        Assert.Equal((1, "Ada"), (order.Id, order.Customer));
        Assert.Equal([10], LineIds(order));
        Assert.Equal(["nut"], order.Lines.Select(line => line.Product));
        Assert.Equal(4, order.Lines[0].Quantity);

        Assert.Equal([12], LineIds(Mapper<FlatRow, Order>.Map(rows[1])));
        Assert.Empty(Mapper<Order>.Map(rows[3]).Lines);
        Assert.Null(Mapper<FlatRow, Order>.Map(null!));
    }

    [Fact]
    public void FillingAnExistingObjectLeavesItsCollectionsAlone()
    {
        FlatRow[] rows = Sample();
        Order existing = new() { Id = 99, Lines = [new Line { Id = 500 }] };
        List<Line> before = existing.Lines;

        Order returned = Mapper<Order>.Map(rows[0], existing);

        Assert.Same(existing, returned);
        Assert.Equal((1, "Ada"), (existing.Id, existing.Customer));
        Assert.Same(before, existing.Lines);
        Assert.Equal([500], LineIds(existing));

        Order empty = new();
        Mapper<FlatRow, Order>.Map(rows[1], empty);
        Assert.Equal(2, empty.Id);
        Assert.Empty(empty.Lines);
    }

    [Fact]
    public void AClassThatCollectsButHasNoKeyIsAnErrorNamingTheMember()
    {
        InvalidOperationException many = Assert.Throws<InvalidOperationException>(() => Mapper<NoKeyOrder>.MapAll(Sample()));
        Assert.Contains("NoKeyOrder.Lines", many.Message);
        Assert.Contains("[Key]", many.Message);

        InvalidOperationException one = Assert.Throws<InvalidOperationException>(() => Mapper<NoKeyOrder>.Map(Sample()[0]));
        Assert.Contains("NoKeyOrder.Lines", one.Message);
    }

    [Fact]
    public void AKeyTheSourceDoesNotHaveIsAnErrorNamingTheMember()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Order>.MapAll(new NoIdRow[] { new("Ada", 10) }));

        Assert.Contains("Order.Lines", error.Message);
        Assert.Contains("Id", error.Message);
    }

    [Fact]
    public void ValuesForAClassWithoutAKeyBesideACollectionAreRefused()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Crate>.MapAll(new CrateRow[] { new(1, 10, "a"), new(1, 11, "b") }));

        Assert.Contains("Crate.Notes", error.Message);
    }

    // ---- Names that only look like a collection; the cache of dictionary shapes; preserved references.

    private sealed class SummaryOrder
    {
        public int Id { get; set; }

        public decimal Total { get; set; }
    }

    private sealed class CustomerDto
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public List<SummaryOrder> Orders { get; set; } = [];
    }

    private sealed record CustomerSummary(int Id, string? Name, decimal OrdersTotal, int OrdersCount);

    private sealed class ReportItem
    {
        public string? Name { get; set; }
    }

    private sealed class Report
    {
        public string? Title { get; set; }

        public List<ReportItem> Items { get; set; } = [];
    }

    private sealed record ReportRow(string? Title, string? ItemsName);

    [Fact]
    public void MembersThatOnlyStartWithACollectionsNameAreNotElements()
    {
        CustomerSummary[] summaries = [new(1, "Ada", 99.5m, 3), new(1, "Ada", 99.5m, 3)];

        // No OrdersId, so no order: as before there were folds.
        Assert.Empty(Mapper<CustomerDto>.Map(summaries[0]).Orders);
        Assert.Equal(2, Mapper<CustomerDto>.MapAll(summaries).Count);
        Assert.Contains("Orders", Mapper<CustomerSummary, CustomerDto>.UnmappedMembers);

        // Nor does a class without a key ask for one of the class that holds it.
        Report report = Mapper<Report>.Map(new ReportRow("Q1", "first"));
        Assert.Equal("Q1", report.Title);
        Assert.Empty(report.Items);
        Assert.NotNull(Mapper<ReportRow, Report>.Projection);
    }

    private sealed class Journal
    {
        public int Id { get; set; }

        public string? Name { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    [Fact]
    public void ConfiguringADictionaryPairAnewReplacesItsFolds()
    {
        List<Dictionary<string, object?>> rows =
        [
            new() { ["Id"] = 1, ["Name"] = "a", ["LinesId"] = 10 },
            new() { ["Id"] = 1, ["Name"] = "a", ["LinesId"] = 11 },
        ];

        Assert.Equal("a", Assert.Single(Mapper<Journal>.MapAll(rows)).Name);

        Mapper<Dictionary<string, object?>, Journal>.Configure(map => map.Set(journal => journal.Name, _ => "set"));

        Journal journal = Assert.Single(Mapper<Journal>.MapAll(rows));
        Assert.Equal("set", journal.Name);
        Assert.Equal([10, 11], journal.Lines.Select(line => line.Id));
    }

    [Fact]
    public void TheOrderOfADictionarysKeysDoesNotMatter()
    {
        List<Dictionary<string, object?>> rows =
        [
            new() { ["LinesId"] = 10, ["Id"] = 1 },
            new() { ["Id"] = 1, ["LinesId"] = 11 },
        ];
        List<Dictionary<string, object?>> reversed = [rows[1], rows[0]];

        Assert.Equal([10, 11], LineIds(Assert.Single(Mapper<Order>.MapAll(rows))));
        Assert.Equal([11, 10], LineIds(Assert.Single(Mapper<Order>.MapAll(reversed))));
    }

    private sealed class Tracked
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class TrackedRow
    {
        public int Id { get; set; }

        public int? LinesId { get; set; }
    }

    [Fact]
    public void APairThatPreservesReferencesIsNotFolded()
    {
        Mapper<TrackedRow, Tracked>.Configure(map => map.PreserveReferences());
        TrackedRow row = new() { Id = 1, LinesId = 10 };

        List<Tracked> mapped = Mapper<Tracked>.MapAll(new[] { row, row, new TrackedRow { Id = 1, LinesId = 11 } });

        // One target per source object, as the pair was asked to; sources are not merged by key.
        Assert.Equal(3, mapped.Count);
        Assert.Same(mapped[0], mapped[1]);
        Assert.NotSame(mapped[0], mapped[2]);
    }

    // ==== B. Dictionaries ===================================================================

    [Fact]
    public void AListOfDictionariesIsFolded() => AssertSample(Mapper<Order>.MapAll(SampleDictionaries()));

    [Fact]
    public void TheDictionaryPairThatNamesBothTypesFoldsToo()
    {
        AssertSample(Mapper<Dictionary<string, object?>, Order>.MapAll(SampleDictionaries()));
        AssertSample(Mapper<Order>.MapAll(SampleDictionaries().ToArray()));
        AssertSample(Mapper<Order>.MapAll(SampleDictionaries().Where(row => row.Count > 0)));
    }

    [Fact]
    public void KeysInOtherCaseAndWithUnderscoresAreFound()
    {
        List<Dictionary<string, object?>> rows =
        [
            Row(("id", 1), ("CUSTOMER", "Ada"), ("lines_id", 10), ("Lines_Product", "nut")),
            Row(("id", 2), ("CUSTOMER", "Bo"), ("lines_id", 12), ("Lines_Product", "gear")),
            Row(("id", 1), ("CUSTOMER", "Ada"), ("lines_id", 11), ("Lines_Product", "bolt")),
            Row(("id", 3), ("CUSTOMER", "Cy"), ("lines_id", null), ("Lines_Product", null)),
        ];

        AssertSample(Mapper<Order>.MapAll(rows));
    }

    [Fact]
    public void DictionariesOfTextAreFoldedAndConverted()
    {
        List<Dictionary<string, string>> rows =
        [
            new() { ["Id"] = "1", ["Customer"] = "Ada", ["LinesId"] = "10", ["LinesProduct"] = "nut", ["LinesQuantity"] = "4" },
            new() { ["Id"] = "2", ["Customer"] = "Bo", ["LinesId"] = "12", ["LinesProduct"] = "gear", ["LinesQuantity"] = "1" },
            new() { ["Id"] = "1", ["Customer"] = "Ada", ["LinesId"] = "11", ["LinesProduct"] = "bolt", ["LinesQuantity"] = "2" },
            new() { ["Id"] = "3", ["Customer"] = "Cy", ["LinesId"] = null!, ["LinesProduct"] = null!, ["LinesQuantity"] = null! },
        ];

        List<Order> orders = Mapper<Order>.MapAll(rows);

        AssertSample(orders);
        Assert.Equal([4, 2], orders[0].Lines.Select(line => line.Quantity));
    }

    [Fact]
    public void DictionariesOfNumbersAreFolded()
    {
        List<Dictionary<string, int>> rows =
        [
            new() { ["Id"] = 1, ["LinesId"] = 10, ["LinesQuantity"] = 4 },
            new() { ["Id"] = 1, ["LinesId"] = 11, ["LinesQuantity"] = 2 },
            new() { ["Id"] = 2, ["LinesId"] = 12, ["LinesQuantity"] = 1 },
        ];

        List<Order> orders = Mapper<Order>.MapAll(rows);

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal([10, 11], LineIds(orders[0]));
        Assert.Equal([4, 2], orders[0].Lines.Select(line => line.Quantity));
        Assert.Equal([12], LineIds(orders[1]));
        Assert.All(orders, order => Assert.Null(order.Customer));
    }

    [Fact]
    public void DictionariesDeclaredAsInterfacesAreFolded()
    {
        List<IReadOnlyDictionary<string, object?>> readOnly = [.. SampleDictionaries()];
        List<IDictionary<string, object?>> writable = [.. SampleDictionaries()];

        AssertSample(Mapper<Order>.MapAll(readOnly));
        AssertSample(Mapper<Order>.MapAll(writable));
    }

    [Fact]
    public void ObjectKeysOfDifferentTypesAreDifferentKeys()
    {
        // 1, 1L and "1" are three orders; the second 1 (an int again) joins the first.
        List<Dictionary<string, object?>> rows =
        [
            Row(("Id", 1), ("LinesId", 10)),
            Row(("Id", 1L), ("LinesId", 11)),
            Row(("Id", "1"), ("LinesId", 12)),
            Row(("Id", 1), ("LinesId", 13)),
        ];

        List<Order> orders = Mapper<Order>.MapAll(rows);

        Assert.Equal(3, orders.Count);
        Assert.All(orders, order => Assert.Equal(1, order.Id));
        Assert.Equal([10, 13], LineIds(orders[0]));
        Assert.Equal([11], LineIds(orders[1]));
        Assert.Equal([12], LineIds(orders[2]));
    }

    [Fact]
    public void ElementsWithObjectKeysOfDifferentTypesAreDifferentElements()
    {
        List<Dictionary<string, object?>> rows =
        [
            Row(("Id", 1), ("LinesId", 10), ("TagsId", 1)),
            Row(("Id", 1), ("LinesId", 10L), ("TagsId", 1)),
            Row(("Id", 1), ("LinesId", 10), ("TagsId", 2)),
        ];

        List<Basket> baskets = Mapper<Basket>.MapAll(rows);

        Basket basket = Assert.Single(baskets);
        Assert.Equal([10, 10], basket.Lines.Select(line => line.Id));
        Assert.Equal([1, 2], basket.Tags.Select(tag => tag.Id));
    }

    [Fact]
    public void ANullValueUnderTheElementKeyMeansNoElement()
    {
        List<Order> orders = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("LinesId", null), ("LinesProduct", "ghost")),
            Row(("Id", 1), ("LinesId", 10), ("LinesProduct", "nut")),
            Row(("Id", 2), ("LinesId", null), ("LinesProduct", null)),
        });

        Assert.Equal([1, 2], orders.Select(order => order.Id));
        Assert.Equal([10], LineIds(orders[0]));
        Assert.Empty(orders[1].Lines);
    }

    [Fact]
    public void ANullValueUnderTheRootKeySkipsTheDictionary()
    {
        List<Order> orders = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("LinesId", 10)),
            Row(("Id", null), ("LinesId", 11)),
            Row(("Id", 1), ("LinesId", 12)),
        });

        Order order = Assert.Single(orders);
        Assert.Equal([10, 12], LineIds(order));
    }

    [Fact]
    public void TheFirstDictionaryDecidesWhichKeysAreReadWhenFolding()
    {
        // Customer and LinesProduct are only in the second one: by design they are not read.
        List<Order> orders = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("LinesId", 10)),
            Row(("Id", 1), ("LinesId", 11), ("Customer", "Ada"), ("LinesProduct", "bolt")),
        });

        Order order = Assert.Single(orders);
        Assert.Null(order.Customer);
        Assert.Equal([10, 11], LineIds(order));
        Assert.All(order.Lines, line => Assert.Null(line.Product));
    }

    [Fact]
    public void AFirstDictionaryWithoutKeysForTheLinesMeansEachIsMappedOnItsOwn()
    {
        List<Order> orders = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1)),
            Row(("Id", 1), ("Customer", "Ada"), ("LinesId", 10), ("LinesProduct", "nut")),
        });

        // No fold: two orders, the second with the key only it has, and no lines (a dictionary on its own never collects).
        Assert.Equal([1, 1], orders.Select(order => order.Id));
        Assert.Equal([null, "Ada"], orders.Select(order => order.Customer));
        Assert.All(orders, order => Assert.Empty(order.Lines));
    }

    [Fact]
    public void AFirstDictionaryThatHoldsTheCollectionMemberItselfMeansEachIsMappedOnItsOwn()
    {
        List<Order> orders = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("Lines", new List<Line> { new() { Id = 10 } })),
            Row(("Id", 1), ("Lines", new List<Line> { new() { Id = 11 }, new() { Id = 12 } })),
        });

        Assert.Equal([1, 1], orders.Select(order => order.Id));
        Assert.Equal([10], LineIds(orders[0]));
        Assert.Equal([11, 12], LineIds(orders[1]));
    }

    [Fact]
    public void AnEmptyListOfDictionariesGivesAnEmptyList()
    {
        Assert.Empty(Mapper<Order>.MapAll(new List<Dictionary<string, object?>>()));
        Assert.Empty(Mapper<Order>.MapAll(new List<Dictionary<string, object?>?>()));
    }

    [Fact]
    public void AListOfOnlyNullDictionariesGivesANullForEach()
    {
        // Nothing says what the dictionaries hold, so nothing is folded: each maps on its own.
        List<Order> orders = Mapper<Order>.MapAll(new List<Dictionary<string, object?>?> { null, null });

        Assert.Equal(2, orders.Count);
        Assert.All(orders, Assert.Null);
    }

    [Fact]
    public void ANullFirstDictionaryIsPassedOverAndTheNextOneSpeaksForAll()
    {
        List<Dictionary<string, object?>?> rows = [null, .. SampleDictionaries().Take(2), null, .. SampleDictionaries().Skip(2)];

        AssertSample(Mapper<Dictionary<string, object?>, Order>.MapAll(rows!));
        AssertSample(Mapper<Order>.MapAll(rows));
    }

    [Fact]
    public void CallsWithDifferentKeySetsEachGetTheirOwnShape()
    {
        List<Order> small = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("LinesId", 10)),
            Row(("Id", 1), ("LinesId", 11)),
        });

        List<Order> wide = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("Customer", "Ada"), ("LinesId", 10), ("LinesProduct", "nut"), ("LinesQuantity", 4)),
            Row(("Id", 1), ("Customer", "Ada"), ("LinesId", 11), ("LinesProduct", "bolt"), ("LinesQuantity", 2)),
        });

        List<Order> none = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("Customer", "Ada")),
            Row(("Id", 1), ("Customer", "Bo")),
        });

        List<Order> smallAgain = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 7), ("LinesId", 70)),
            Row(("Id", 7), ("LinesId", 71)),
        });

        Assert.Equal([10, 11], LineIds(Assert.Single(small)));
        Assert.Null(small[0].Customer);

        Order wideOrder = Assert.Single(wide);
        Assert.Equal("Ada", wideOrder.Customer);
        Assert.Equal(["nut", "bolt"], wideOrder.Lines.Select(line => line.Product));
        Assert.Equal([4, 2], wideOrder.Lines.Select(line => line.Quantity));

        Assert.Equal(["Ada", "Bo"], none.Select(order => order.Customer));
        Assert.All(none, order => Assert.Empty(order.Lines));

        Assert.Equal(7, Assert.Single(smallAgain).Id);
        Assert.Equal([70, 71], LineIds(smallAgain[0]));
    }

    [Fact]
    public void MoreKeySetsThanTheCacheHoldsAllStillFoldCorrectly()
    {
        for (int round = 0; round < 2; round++)
        {
            for (int shape = 0; shape < 24; shape++)
            {
                string extra = "Extra" + shape;

                List<Order> orders = Mapper<Order>.MapAll(new List<Dictionary<string, object?>>
                {
                    Row(("Id", shape), ("LinesId", 1), (extra, "x")),
                    Row(("Id", shape), ("LinesId", 2), (extra, "y")),
                    Row(("Id", shape + 100), ("LinesId", 3), (extra, "z")),
                });

                Assert.Equal([shape, shape + 100], orders.Select(order => order.Id));
                Assert.Equal([1, 2], LineIds(orders[0]));
                Assert.Equal([3], LineIds(orders[1]));
            }
        }
    }

    [Fact]
    public void SiblingAndNestedCollectionsAreFoldedFromDictionaries()
    {
        List<Basket> baskets = Mapper<Basket>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Id", 1), ("LinesId", 10), ("TagsId", 1), ("TagsText", "vip")),
            Row(("Id", 1), ("LinesId", 10), ("TagsId", 2), ("TagsText", "eu")),
            Row(("Id", 1), ("LinesId", 11), ("TagsId", 1), ("TagsText", "vip")),
            Row(("Id", 1), ("LinesId", 11), ("TagsId", 2), ("TagsText", "eu")),
            Row(("Id", 2), ("LinesId", null), ("TagsId", 3), ("TagsText", "new")),
        });

        Assert.Equal([1, 2], baskets.Select(basket => basket.Id));
        Assert.Equal([10, 11], baskets[0].Lines.Select(line => line.Id));
        Assert.Equal(["vip", "eu"], baskets[0].Tags.Select(tag => tag.Text));
        Assert.Empty(baskets[1].Lines);
        Assert.Equal([3], baskets[1].Tags.Select(tag => tag.Id));

        List<Shopper> shoppers = Mapper<Shopper>.MapAll(new List<Dictionary<string, object?>>
        {
            Row(("Name", "Ada"), ("PurchasesId", 1), ("PurchasesLinesId", 10), ("PurchasesLinesProduct", "nut")),
            Row(("Name", "Ada"), ("PurchasesId", 2), ("PurchasesLinesId", 12), ("PurchasesLinesProduct", "gear")),
            Row(("Name", "Bo"), ("PurchasesId", null), ("PurchasesLinesId", null), ("PurchasesLinesProduct", null)),
            Row(("Name", "Ada"), ("PurchasesId", 1), ("PurchasesLinesId", 11), ("PurchasesLinesProduct", "bolt")),
        });

        Assert.Equal(["Ada", "Bo"], shoppers.Select(shopper => shopper.Name));
        Assert.Equal([1, 2], shoppers[0].Purchases.Select(purchase => purchase.Id));
        Assert.Equal([10, 11], shoppers[0].Purchases[0].Lines.Select(line => line.Id));
        Assert.Equal([12], shoppers[0].Purchases[1].Lines.Select(line => line.Id));
        Assert.Empty(shoppers[1].Purchases);
    }

    [Fact]
    public void OneDictionaryOnItsOwnIsNotFoldedAsBefore()
    {
        // The keys that start with Lines are not read: a dictionary alone never collects.
        Order order = Mapper<Order>.Map(Row(("Id", 1), ("Customer", "Ada"), ("LinesId", 10), ("LinesProduct", "nut")));

        Assert.Equal((1, "Ada"), (order.Id, order.Customer));
        Assert.Empty(order.Lines);

        Order same = Mapper<Dictionary<string, object?>, Order>.Map(Row(("Id", 2), ("LinesId", 11)));
        Assert.Equal(2, same.Id);
        Assert.Empty(same.Lines);
    }

    [Fact]
    public void OneDictionaryWithAListUnderTheMembersNameStillFillsIt()
    {
        Order order = Mapper<Order>.Map(Row(
            ("Id", 5),
            ("Lines", new List<Line> { new() { Id = 10, Product = "nut" }, new() { Id = 11, Product = "bolt" } })));

        Assert.Equal(5, order.Id);
        Assert.Equal([10, 11], LineIds(order));
        Assert.Equal(["nut", "bolt"], order.Lines.Select(line => line.Product));
    }

    [Fact]
    public void ADictionaryFillsAnExistingObjectAndLeavesItsLinesAlone()
    {
        Order existing = new() { Id = 1, Lines = [new Line { Id = 500 }] };

        Mapper<Order>.Map(Row(("Id", 9), ("LinesId", 10)), existing);

        Assert.Equal(9, existing.Id);
        Assert.Equal([500], LineIds(existing));
    }

    // ==== C. Ordinary pairs are not broken ==================================================

    private sealed class LineDto
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    private sealed class OrderWithLineDtos
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<LineDto> Lines { get; set; } = [];
    }

    private static List<OrderWithLineDtos> SameIdTwice() =>
    [
        new() { Id = 1, Customer = "Ada", Lines = [new LineDto { Id = 10, Product = "nut" }] },
        new() { Id = 1, Customer = "Ada", Lines = [new LineDto { Id = 11, Product = "bolt" }] },
        new() { Id = 2, Customer = "Bo", Lines = [] },
    ];

    [Fact]
    public void ACollectionMemberOnTheSourceIsMappedElementByElementInMap()
    {
        OrderWithLineDtos source = SameIdTwice()[0];

        Order order = Mapper<Order>.Map(source);

        Assert.Equal((1, "Ada"), (order.Id, order.Customer));
        Assert.Equal([10], LineIds(order));
        Assert.Equal(["nut"], order.Lines.Select(line => line.Product));
        Assert.Equal([10], LineIds(Mapper<OrderWithLineDtos, Order>.Map(source)));
    }

    [Fact]
    public void ACollectionMemberOnTheSourceGivesOneTargetPerSourceInMapAll()
    {
        foreach (List<Order> orders in new[]
        {
            Mapper<Order>.MapAll(SameIdTwice()),
            Mapper<OrderWithLineDtos, Order>.MapAll(SameIdTwice()),
            Mapper<Order>.MapAll(SameIdTwice().ToArray()),
        })
        {
            Assert.Equal([1, 1, 2], orders.Select(order => order.Id));
            Assert.Equal([10], LineIds(orders[0]));
            Assert.Equal([11], LineIds(orders[1]));
            Assert.Empty(orders[2].Lines);
        }
    }

    [Fact]
    public void ACollectionMemberOnTheSourceStillFillsAnExistingTarget()
    {
        Order existing = new() { Id = 99, Lines = [new Line { Id = 500 }] };

        Mapper<Order>.Map(SameIdTwice()[1], existing);

        Assert.Equal(1, existing.Id);
        Assert.Equal([11], LineIds(existing));
    }

    private sealed class OrderHeader
    {
        public int Id { get; set; }

        public string? Customer { get; set; }
    }

    private sealed class OrderSeeded
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [new Line { Id = -1 }];
    }

    [Fact]
    public void ASourceWithNoValuesForTheCollectionLeavesItAloneAndListsItAsUnmapped()
    {
        OrderSeeded order = Mapper<OrderSeeded>.Map(new OrderHeader { Id = 4, Customer = "Ada" });

        Assert.Equal((4, "Ada"), (order.Id, order.Customer));
        Assert.Equal([-1], order.Lines.Select(line => line.Id));
        Assert.Equal(["Lines"], Mapper<OrderHeader, OrderSeeded>.UnmappedMembers);

        List<OrderSeeded> many = Mapper<OrderSeeded>.MapAll(new[] { new OrderHeader { Id = 4 }, new OrderHeader { Id = 4 } });
        Assert.Equal(2, many.Count);
        Assert.All(many, one => Assert.Equal([-1], one.Lines.Select(line => line.Id)));
    }

    [Fact]
    public void ATargetThatCollectsNeedsNoKeyWhenTheSourceHasNothingToCollectFrom()
    {
        NoKeyOrder order = Mapper<NoKeyOrder>.Map(new OrderHeader { Id = 4, Customer = "Ada" });

        Assert.Equal("Ada", order.Customer);
        Assert.Empty(order.Lines);
        Assert.Equal(["Lines"], Mapper<OrderHeader, NoKeyOrder>.UnmappedMembers);
        Assert.Equal(2, Mapper<NoKeyOrder>.MapAll(new[] { new OrderHeader { Id = 1 }, new OrderHeader { Id = 1 } }).Count);
    }

    private sealed class TotalLine
    {
        public int Total { get; set; }
    }

    private sealed class OrderTotals
    {
        public int Id { get; set; }

        public int LinesTotal { get; set; }

        public List<TotalLine> Lines { get; set; } = [];
    }

    private sealed record TotalsRow(int Id, int LinesTotal);

    [Fact]
    public void AValueThatAMemberTakesDoesNotStartACollection()
    {
        OrderTotals order = Mapper<OrderTotals>.Map(new TotalsRow(1, 42));

        Assert.Equal((1, 42), (order.Id, order.LinesTotal));
        Assert.Empty(order.Lines);
        Assert.Contains("Lines", Mapper<TotalsRow, OrderTotals>.UnmappedMembers);

        List<OrderTotals> orders = Mapper<OrderTotals>.MapAll(new TotalsRow[] { new(1, 10), new(1, 20) });
        Assert.Equal([10, 20], orders.Select(one => one.LinesTotal));
        Assert.All(orders, one => Assert.Empty(one.Lines));
    }

    [Fact]
    public void ACopyOfAClassGivesOneCopyPerElementEvenWhenIdsRepeat()
    {
        Order first = new() { Id = 1, Customer = "Ada", Lines = [new Line { Id = 10 }] };
        Order second = new() { Id = 1, Customer = "Ada", Lines = [new Line { Id = 11 }] };

        List<Order> copies = Mapper<Order>.MapAll(new List<Order> { first, second, first });

        Assert.Equal(3, copies.Count);
        Assert.All(copies, copy => Assert.NotSame(first, copy));
        Assert.NotSame(copies[0], copies[2]);
        Assert.Equal([10], LineIds(copies[0]));
        Assert.Equal([11], LineIds(copies[1]));
        Assert.Equal([10], LineIds(copies[2]));
        Assert.Same(first.Lines, copies[0].Lines);
    }

    private sealed class PreservedSource
    {
        public int Id { get; set; }

        public List<LineDto> Lines { get; set; } = [];
    }

    private sealed class PreservedOrder
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    [Fact]
    public void WithPreservedReferencesOneSourceIsOneTargetAndNothingIsMergedByKey()
    {
        Mapper<PreservedSource, PreservedOrder>.Configure(map => map.PreserveReferences());

        PreservedSource a = new() { Id = 1, Lines = [new LineDto { Id = 10 }] };
        PreservedSource b = new() { Id = 1, Lines = [new LineDto { Id = 11 }] };

        List<PreservedOrder> orders = Mapper<PreservedOrder>.MapAll(new List<PreservedSource> { a, b, a });

        Assert.Equal(3, orders.Count);
        Assert.Same(orders[0], orders[2]);
        Assert.NotSame(orders[0], orders[1]);
        Assert.Equal([10], orders[0].Lines.Select(line => line.Id));
        Assert.Equal([11], orders[1].Lines.Select(line => line.Id));
    }

    private class FlatBase
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public int? LinesId { get; set; }

        public string? LinesProduct { get; set; }
    }

    private sealed class FlatDerived : FlatBase
    {
        public string? Extra { get; set; }
    }

    private class DerivedOrder
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed class DerivedOrderEx : DerivedOrder
    {
        public string? Extra { get; set; }
    }

    [Fact]
    public void APairConfiguredWithDerivedPairsIsNotFolded()
    {
        Mapper<FlatBase, DerivedOrder>.Configure(map => map.Derived<FlatDerived, DerivedOrderEx>());

        List<DerivedOrder> orders = Mapper<DerivedOrder>.MapAll(new List<FlatBase>
        {
            new() { Id = 1, Customer = "Ada", LinesId = 10, LinesProduct = "nut" },
            new() { Id = 1, Customer = "Ada", LinesId = 11, LinesProduct = "bolt" },
            new FlatDerived { Id = 2, Customer = "Bo", LinesId = 12, Extra = "e" },
        });

        Assert.Equal([1, 1, 2], orders.Select(order => order.Id));
        Assert.Equal(typeof(DerivedOrder), orders[0].GetType());
        Assert.Equal(typeof(DerivedOrder), orders[1].GetType());
        Assert.Equal(typeof(DerivedOrderEx), orders[2].GetType());
        Assert.Equal("e", ((DerivedOrderEx)orders[2]).Extra);
    }

    [Fact]
    public void AProjectionOfAPairThatFoldsIsRefusedAndNotLeftWithoutTheCollection()
    {
        NotSupportedException error = Assert.Throws<NotSupportedException>(() => Mapper<FlatRow, Order>.Projection);

        Assert.Contains("Order.Lines", error.Message);
    }

    [Fact]
    public void AProjectionOfAnOrdinaryCollectionMemberStillFillsIt()
    {
        Expression<Func<OrderWithLineDtos, Order>> projection = Mapper<OrderWithLineDtos, Order>.Projection;

        MemberInitExpression body = Assert.IsType<MemberInitExpression>(projection.Body);
        Assert.Contains("Lines", body.Bindings.Select(binding => binding.Member.Name));

        Order order = projection.Compile()(SameIdTwice()[0]);
        Assert.Equal(1, order.Id);
        Assert.Equal([10], LineIds(order));
        Assert.Equal(["nut"], order.Lines.Select(line => line.Product));
    }

    private sealed class NLine
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public int? NotesId { get; set; }

        public string? NotesText { get; set; }
    }

    private sealed class NOrder
    {
        public int Id { get; set; }

        public List<NLine> Lines { get; set; } = [];
    }

    private sealed class NoteDto
    {
        public int Id { get; set; }

        public string? Text { get; set; }
    }

    private sealed class NLineDto
    {
        public int Id { get; set; }

        public string? Product { get; set; }

        public List<NoteDto> Notes { get; set; } = [];
    }

    private sealed class NOrderDto
    {
        public int Id { get; set; }

        public List<NLineDto> Lines { get; set; } = [];
    }

    private static NOrder NestedOrder(int id) => new()
    {
        Id = id,
        Lines =
        [
            new NLine { Id = 10, Product = "nut", NotesId = 1, NotesText = "a" },
            new NLine { Id = 10, Product = "nut", NotesId = 2, NotesText = "b" },
            new NLine { Id = 11, Product = "bolt", NotesId = null, NotesText = null },
        ],
    };

    [Fact]
    public void ACollectionMemberWhoseElementsCouldFoldIsStillMappedElementByElement()
    {
        NOrderDto dto = Mapper<NOrder, NOrderDto>.Map(NestedOrder(1));

        // Three lines, not two: the two with Id 10 are not merged, each holds the one note of its own row.
        Assert.Equal([10, 10, 11], dto.Lines.Select(line => line.Id));
        Assert.Equal([1, 1, 0], dto.Lines.Select(line => line.Notes.Count));
        Assert.Equal([1, 2], dto.Lines.Take(2).Select(line => line.Notes[0].Id));

        List<NOrderDto> many = Mapper<NOrderDto>.MapAll(new List<NOrder> { NestedOrder(1), NestedOrder(1) });
        Assert.Equal([1, 1], many.Select(one => one.Id));
        Assert.All(many, one => Assert.Equal(3, one.Lines.Count));
    }

    [Fact]
    public void TheSameElementsMappedAsAListOfTheirOwnAreFolded()
    {
        List<NLineDto> lines = Mapper<NLineDto>.MapAll(NestedOrder(1).Lines);

        Assert.Equal([10, 11], lines.Select(line => line.Id));
        Assert.Equal([1, 2], lines[0].Notes.Select(note => note.Id));
        Assert.Empty(lines[1].Notes);
    }

    // ---- Keys of several parts, keys a member takes, classes without a key, a key by coincidence.

    private sealed class Slot
    {
        [Key]
        public string? Code { get; set; }

        [Key]
        public int Bay { get; set; }

        public string? Label { get; set; }
    }

    private sealed class Rack
    {
        public int Id { get; set; }

        public List<Slot> Slots { get; set; } = [];
    }

    private sealed record HalfKeyRow(int Id, string? SlotsCode, string? SlotsLabel);

    private sealed record WholeKeyRow(int Id, string? SlotsCode, int? SlotsBay, string? SlotsLabel);

    [Fact]
    public void AnElementKeyOfSeveralPartsMustBeThereInFull()
    {
        List<Rack> half = Mapper<Rack>.MapAll(new HalfKeyRow[] { new(1, "a", "x"), new(1, "b", "y") });

        Assert.Equal(2, half.Count);
        Assert.All(half, rack => Assert.Empty(rack.Slots));

        Rack whole = Assert.Single(Mapper<Rack>.MapAll(new WholeKeyRow[] { new(1, "a", 1, "x"), new(1, "a", 2, "y"), new(1, null, 3, "z") }));

        Assert.Equal([("a", 1, "x"), ("a", 2, "y")], whole.Slots.Select(slot => (slot.Code!, slot.Bay, slot.Label!)));
    }

    private sealed class Bundle
    {
        public int Id { get; set; }

        public int LinesId { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    private sealed record BundleRow(int Id, int LinesId, string? LinesProduct);

    [Fact]
    public void AnElementKeyThatAMemberOfTheParentTakesStartsNoCollection()
    {
        List<Bundle> bundles = Mapper<Bundle>.MapAll(new BundleRow[] { new(1, 10, "nut"), new(1, 11, "bolt") });

        Assert.Equal([10, 11], bundles.Select(bundle => bundle.LinesId));
        Assert.All(bundles, bundle => Assert.Empty(bundle.Lines));

        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("LinesId", typeof(int));
        table.Rows.Add(1, 10);
        table.Rows.Add(1, 11);

        Assert.Equal([10, 11], Mapper<Bundle>.MapAll(table).Select(bundle => bundle.LinesId));
    }

    private sealed class Remark
    {
        public string? Text { get; set; }
    }

    private sealed class Part
    {
        public int Id { get; set; }

        public List<Remark> Remarks { get; set; } = [];
    }

    private sealed class Machine
    {
        public int Id { get; set; }

        public List<Part> Parts { get; set; } = [];
    }

    private sealed record MachineRow(int Id, int? PartsId, string? PartsRemarksText);

    [Fact]
    public void ValuesForAClassWithoutAKeyInsideACollectedElementAreRefused()
    {
        // Each remark repeats its part's row, and nothing could tell the parts apart again.
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(
            () => Mapper<Machine>.MapAll(new MachineRow[] { new(1, 10, "a"), new(1, 10, "b"), new(1, 11, "c") }));

        Assert.Contains("Part.Remarks", error.Message);
        Assert.Contains("[Key]", error.Message);
    }

    private sealed class Squad
    {
        public string? Name { get; set; }

        public List<Line> Members { get; set; } = [];
    }

    private sealed record SquadRow(string? Name, int MembersId);

    [Fact]
    public void AnElementKeyThereByCoincidenceIsNamedInTheErrorAndCanBeIgnored()
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper<Squad>.Map(new SquadRow("a", 7)));

        Assert.Contains("MembersId", error.Message);
        Assert.Contains("ignore", error.Message);

        Mapper<SquadRow, Squad>.Configure(map => map.Ignore(squad => squad.Members));

        Squad squad = Mapper<Squad>.Map(new SquadRow("a", 7));
        Assert.Equal("a", squad.Name);
        Assert.Empty(squad.Members);
        Assert.Equal(2, Mapper<Squad>.MapAll(new SquadRow[] { new("a", 7), new("a", 8) }).Count);
    }

    private sealed class Docket
    {
        public int Id { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    [Fact]
    public void ManyShapesInARowAllFoldAndAKeyAsWrittenIsPreferred()
    {
        for (int shape = 0; shape < 40; shape++)
        {
            List<Dictionary<string, object?>> rows = [new() { ["Id"] = 1, ["LinesId"] = 10, [$"Extra{shape}"] = shape }];

            Assert.Equal([10], Assert.Single(Mapper<Docket>.MapAll(rows)).Lines.Select(line => line.Id));
        }

        // Both ID and Id: the one written as the member is read, as from one dictionary on its own.
        List<Dictionary<string, object?>> both = [new() { ["ID"] = 5, ["Id"] = 2, ["LinesId"] = 10 }];

        Assert.Equal(2, Assert.Single(Mapper<Docket>.MapAll(both)).Id);
    }
}
