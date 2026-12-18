using System.Data;
using System.Reflection;
using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>
/// Open puts: a target that is asked for a type it has no put of its own for,
/// and gives one, or null. And <c>TryFor</c>, which says whether a method
/// can be had without a sample.
/// </summary>
public sealed class TargetOpenPutTests
{
    public enum Status
    {
        Open = 1,
        Closed = 2,
    }

    public readonly record struct Money(decimal Amount, string Currency);

    private sealed class Address
    {
        public string? City { get; set; }
    }

    private sealed class Ticket
    {
        public int Id { get; set; }

        public Status Status { get; set; }

        public Status? Previous { get; set; }

        public Money Price { get; set; }

        public Address? Address { get; set; }

        public List<int> Scores { get; set; } = [];
    }

    private static Delegate? MakeEnumPut<T>() where T : struct
        => (Action<StringBuilder, string, T>)((writer, name, value) => writer.Append(name).Append(":enum ").Append(value).Append(';'));

    private static Delegate? MakeEnumElementPut<T>() where T : struct
        => (Action<StringBuilder, T>)((writer, value) => writer.Append("enum ").Append(value).Append(';'));

    private static Delegate? Invoke(string method, Type type)
        => (Delegate?)typeof(TargetOpenPutTests).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type).Invoke(null, null);

    private static Func<Type, Delegate?> Enums => type => type.IsEnum ? Invoke(nameof(MakeEnumPut), type) : null;

    private static Func<Type, Delegate?> EnumElements => type => type.IsEnum ? Invoke(nameof(MakeEnumElementPut), type) : null;

    [Fact]
    public void WithoutAnOpenPutAnEnumIsItsNumber()
    {
        Assert.Equal("{N:Status:int=2;}", new ProbeTarget().Text(new Holder { Status = Status.Closed }));
    }

    private sealed class Holder
    {
        public Status Status { get; set; }
    }

    [Fact]
    public void AnEnumIsWrittenByTheOpenPutForIt()
    {
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [Enums] });

        Assert.Equal("{N:Status:enum Closed;}", target.Text(new Holder { Status = Status.Closed }));
    }

    [Fact]
    public void AnOpenPutForAnEnumTakesThePlaceOfTheExactPutsOfItsNumberType()
    {
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [Enums], Puts = ["int"] });

        Assert.Equal("{N:Status:enum Open;}", target.Text(new Holder { Status = Status.Open }));
    }

    [Fact]
    public void ANullableOfTheTypeIsAskedAsTheUnderlyingTypeAndAMissingValueIsTheNullPut()
    {
        List<Type> asked = [];
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [type => Recorded(asked, type, Enums)] });
        Ticket ticket = new() { Status = Status.Open, Previous = null };

        string text = target.Text(ticket);

        Assert.Contains("N:Previous:null;", text);
        Assert.Contains("N:Status:enum Open;", text);
        Assert.DoesNotContain(asked, type => Nullable.GetUnderlyingType(type) != null);
        Assert.Contains(typeof(Status), asked);

        ticket.Previous = Status.Closed;

        Assert.Contains("N:Previous:enum Closed;", target.Text(ticket));
    }

    private static Delegate? Recorded(List<Type> asked, Type type, Func<Type, Delegate?> inner)
    {
        lock (asked)
        {
            asked.Add(type);
        }

        return inner(type);
    }

    [Fact]
    public void AStructCanBeWrittenByAnOpenPut()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(Money) ? (Action<StringBuilder, string, Money>)((writer, name, value) => writer.Append(name).Append(':').Append(value.Amount).Append(value.Currency).Append(';')) : null],
        });

        Ticket ticket = new() { Price = new Money(5m, "NOK"), Status = Status.Open };

        Assert.Contains("N:Price:5NOK;", target.Text(ticket));
    }

    [Fact]
    public void AStructIsAnObjectWhenNoOpenPutAnswers()
    {
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [_ => null] });

        Assert.Contains("N:Price{N:Amount:decimal=5;N:Currency:string=NOK;}", target.Text(new Ticket { Price = new Money(5m, "NOK") }));
    }

    [Fact]
    public void AClassIsWrittenByTheTargetWhenAnOpenPutAnswersForIt()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(Address) ? (Action<StringBuilder, string, Address>)((writer, name, value) => writer.Append(name).Append(":address ").Append(value.City).Append(';')) : null],
        });

        Ticket ticket = new() { Address = new Address { City = "Oslo" } };

        Assert.Contains("N:Address:address Oslo;", target.Text(ticket));
        Assert.DoesNotContain("N:Address{", target.Text(ticket));
        Assert.Contains("Address", target.Names<Ticket>());
        Assert.DoesNotContain("Ticket.Address", target.Unwritten<Ticket>());
    }

    [Fact]
    public void ACollectionIsWrittenByTheTargetWhenAnOpenPutAnswersForIt()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(List<int>) ? (Action<StringBuilder, string, List<int>>)((writer, name, value) => writer.Append(name).Append(":list ").Append(value.Count).Append(';')) : null],
        });

        Assert.Contains("N:Scores:list 3;", target.Text(new Ticket { Scores = [1, 2, 3] }));
    }

    [Fact]
    public void AnElementIsWrittenByTheOpenElementPutForIt()
    {
        ProbeTarget target = new(new ProbeOptions { OpenElementPuts = [EnumElements] });
        List<Status> statuses = [Status.Open, Status.Closed];

        Assert.Equal("[enum Open;enum Closed;]", target.TextOfAll(statuses));
        Assert.Equal("enum Closed;", target.Text(Status.Closed));
    }

    [Fact]
    public void AnOpenPutDoesNotAnswerForAnElementAndTheOtherWayAround()
    {
        ProbeTarget named = new(new ProbeOptions { OpenPuts = [Enums] });
        ProbeTarget elements = new(new ProbeOptions { OpenElementPuts = [EnumElements] });
        List<Status> statuses = [Status.Open];

        Assert.Equal("[int 1;]", named.TextOfAll(statuses));
        Assert.Equal("{N:Status:int=1;}", elements.Text(new Holder { Status = Status.Open }));
    }

    [Fact]
    public void AnExactPutIsNotAskedFor()
    {
        List<Type> asked = [];
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [type => Recorded(asked, type, _ => null)] });

        target.Text(new Ticket { Id = 1, Status = Status.Open, Address = new Address { City = "Oslo" } });

        Assert.DoesNotContain(typeof(int), asked);
        Assert.DoesNotContain(typeof(string), asked);
        Assert.Contains(typeof(Status), asked);
        Assert.Contains(typeof(Address), asked);
    }

    [Fact]
    public void SeveralOpenPutsAreAskedInTheOrderTheyWereRegisteredAndTheFirstAnswerIsUsed()
    {
        List<string> asked = [];
        Func<Type, Delegate?> none = type =>
        {
            asked.Add("none:" + type.Name);
            return null;
        };

        Func<Type, Delegate?> first = type =>
        {
            asked.Add("first:" + type.Name);
            return type == typeof(Status) ? (Action<StringBuilder, string, Status>)((writer, name, value) => writer.Append(name).Append(":first;")) : null;
        };

        Func<Type, Delegate?> second = type =>
        {
            asked.Add("second:" + type.Name);
            return type.IsEnum ? Invoke(nameof(MakeEnumPut), type) : null;
        };

        ProbeTarget target = new(new ProbeOptions { OpenPuts = [none, first, second] });

        Assert.Equal("{N:Status:first;}", target.Text(new Holder { Status = Status.Open }));
        Assert.Equal(["none:Status", "first:Status"], asked);
    }

    [Fact]
    public void ALaterOpenPutIsAskedWhenTheEarlierOnesDoNotAnswer()
    {
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [_ => null, Enums] });

        Assert.Equal("{N:Status:enum Open;}", target.Text(new Holder { Status = Status.Open }));
    }

    [Fact]
    public void AnOpenPutIsAskedOncePerTypePerTarget()
    {
        List<Type> asked = [];
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [type => Recorded(asked, type, Enums)] });
        Ticket ticket = new() { Status = Status.Open, Previous = Status.Closed, Address = new Address { City = "a" } };
        object boxed = Status.Open;
        Dictionary<string, Status> byName = new() { ["a"] = Status.Open };

        for (int index = 0; index < 20; index++)
        {
            target.Text(ticket);
            target.Text(boxed);
            target.Text(byName);
            target.TextOfAll(new List<Ticket> { ticket });
        }

        Assert.Equal(1, asked.Count(type => type == typeof(Status)));
        Assert.Equal(1, asked.Count(type => type == typeof(Address)));
        Assert.Equal(asked.Count, asked.Distinct().Count());
    }

    [Fact]
    public void AnOpenPutIsAskedOnceWhateverTheShapesOfTheRowsAre()
    {
        List<Type> asked = [];
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [type => Recorded(asked, type, Enums)] });
        DataTable first = new();
        first.Columns.Add("Id", typeof(int));
        first.Columns.Add("State", typeof(Status));
        first.Rows.Add(1, Status.Open);
        DataTable second = new();
        second.Columns.Add("Id", typeof(int));
        second.Columns.Add("Name", typeof(string));
        second.Columns.Add("State", typeof(Status));
        second.Rows.Add(1, "a", Status.Closed);

        target.TextOfAll(first);
        target.TextOfAll(second);
        target.TextOfAll(first);

        Assert.Equal(asked.Count, asked.Distinct().Count());
    }

    [Fact]
    public void ANullAnswerIsKeptToo()
    {
        int asked = 0;
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type =>
            {
                if (type == typeof(Address))
                {
                    asked++;
                }

                return null;
            }],
        });

        Ticket ticket = new() { Address = new Address { City = "a" } };

        target.Text(ticket);
        target.Text(ticket);
        target.Text(new List<Ticket> { ticket }.ToArray());

        Assert.Equal(1, asked);
    }

    [Fact]
    public void ADelegateOfAnotherTypeIsAnInvalidOperation()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(Status) ? (Action<StringBuilder, string, object>)((writer, name, value) => { }) : null],
        });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => target.Text(new Holder { Status = Status.Open }));

        Assert.Contains("ProbeTarget", error.Message, StringComparison.Ordinal);
        Assert.Contains("Status", error.Message, StringComparison.Ordinal);
        Assert.Contains("Action<StringBuilder, String, Object>", error.Message, StringComparison.Ordinal);
        Assert.Contains("Action<StringBuilder, String, Status>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementPutOfTheWrongKindIsAnInvalidOperationToo()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenElementPuts = [type => type == typeof(Status) ? (Action<StringBuilder, string, Status>)((writer, name, value) => { }) : null],
        });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => target.TextOfAll(new List<Status> { Status.Open }));

        Assert.Contains("PutElement", error.Message, StringComparison.Ordinal);
        Assert.Contains("Action<StringBuilder, Status>", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADelegateOfASubtypeOrAnotherEnumIsNotTheExactAction()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(Status) ? (Action<StringBuilder, string, DayOfWeek>)((writer, name, value) => { }) : null],
        });

        Assert.Throws<InvalidOperationException>(() => target.Text(new Holder { Status = Status.Open }));
    }

    [Fact]
    public void AnOpenPutAfterTheFirstMethodIsCompiledIsAnInvalidOperation()
    {
        ProbeTarget target = new();

        target.Text(new Holder());

        Assert.Throws<InvalidOperationException>(target.RegisterOpenLate);
        Assert.Throws<InvalidOperationException>(target.RegisterOpenElementLate);
    }

    [Fact]
    public void ANullOpenPutIsAnArgumentNullException()
    {
        ProbeTarget target = new();

        Assert.Throws<ArgumentNullException>(target.RegisterNullOpen);
        Assert.Throws<ArgumentNullException>(target.RegisterNullOpenElement);
    }

    [Fact]
    public void TheClassAnObjectMemberHoldsIsAskedFor()
    {
        ProbeTarget target = new(new ProbeOptions { OpenPuts = [Enums] });
        Dictionary<string, object?> values = new() { ["a"] = Status.Closed };

        Assert.Equal("{N:a:enum Closed;}", target.Text(values));
    }

    [Fact]
    public void ATargetWithoutOpenPutsWritesAsBefore()
    {
        PlainTarget target = new();

        Assert.Equal("{N:City:string=Oslo;}", target.Text(new Address { City = "Oslo" }));
    }

    // ---- TryFor ----

    private sealed class Flagged
    {
        public bool Active { get; set; }
    }

    [Fact]
    public void TryForGivesTheMethodForAClass()
    {
        ProbeTarget target = new();

        Assert.True(target.TryFor(out Action<Address, StringBuilder>? write));
        Assert.Same(target.For<Address>(), write);

        StringBuilder writer = new();
        write!(new Address { City = "Oslo" }, writer);

        Assert.Equal("{N:City:string=Oslo;}", writer.ToString());
    }

    [Fact]
    public void TryForGivesTheMethodForASequenceAndASingleValue()
    {
        ProbeTarget target = new();

        Assert.True(target.TryFor(out Action<List<Address>, StringBuilder>? list));
        Assert.NotNull(list);
        Assert.True(target.TryFor(out Action<int, StringBuilder>? number));
        Assert.NotNull(number);
        Assert.True(target.TryFor(out Action<Dictionary<string, int>, StringBuilder>? dictionary));
        Assert.NotNull(dictionary);
    }

    [Fact]
    public void TryForIsFalseWhereASampleIsNeeded()
    {
        ProbeTarget target = new();

        Assert.False(target.TryFor(out Action<DataRow, StringBuilder>? row));
        Assert.Null(row);
        Assert.False(target.TryFor(out Action<System.Data.Common.DbDataReader, StringBuilder>? reader));
        Assert.Null(reader);
        Assert.False(target.TryFor(out Action<IDataRecord, StringBuilder>? record));
        Assert.Null(record);
        Assert.False(target.TryFor(out Action<object, StringBuilder>? any));
        Assert.Null(any);
    }

    [Fact]
    public void ASampleTakesWhereTryForIsFalse()
    {
        ProbeTarget target = new();
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(4);

        Assert.False(target.TryFor(out Action<DataRow, StringBuilder>? _));

        Action<DataRow, StringBuilder> write = target.For(table.Rows[0]);
        StringBuilder writer = new();
        write(table.Rows[0], writer);

        Assert.Equal("{N:Id:int=4;}", writer.ToString());
    }

    [Fact]
    public void TryForThrowsWhatForThrowsForATypeThatCannotBeWritten()
    {
        ChosenTarget target = new("int");

        InvalidOperationException fromFor = Assert.Throws<InvalidOperationException>(() => target.For<Flagged>());
        InvalidOperationException fromTry = Assert.Throws<InvalidOperationException>(() => target.TryFor(out Action<Flagged, StringBuilder>? _));

        Assert.Equal(fromFor.Message, fromTry.Message);
    }

    [Fact]
    public void TryForThrowsWhatForThrowsForATableThatHoldsMany()
    {
        ProbeTarget target = new();

        InvalidOperationException fromFor = Assert.Throws<InvalidOperationException>(() => target.For<DataTable>());
        InvalidOperationException fromTry = Assert.Throws<InvalidOperationException>(() => target.TryFor(out Action<DataTable, StringBuilder>? _));

        Assert.Equal(fromFor.Message, fromTry.Message);
    }
}
