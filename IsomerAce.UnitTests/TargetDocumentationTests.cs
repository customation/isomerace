using IsomerAce.Data;
using Microsoft.Data.Sqlite;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Field = IsomerAce.UnitTests.SourceDocumentationTests.Field;

namespace IsomerAce.UnitTests;

/// <summary>The examples of docs/targets.md, as they are written there.</summary>
public sealed class TargetDocumentationTests : IDisposable
{
    public sealed class Address
    {
        public string? City { get; set; }

        public string? Street { get; set; }
    }

    public sealed class Line
    {
        public string? Product { get; set; }

        public int Quantity { get; set; }
    }

    public sealed class Order
    {
        public int Id { get; set; }

        public string? Customer { get; set; }

        public Address? Address { get; set; }

        public decimal Total { get; set; }

        public DateTime? Placed { get; set; }

        public List<Line> Lines { get; set; } = [];
    }

    public sealed class JsonTarget : Target<Utf8JsonWriter, JsonEncodedText>
    {
        public JsonTarget()
            : base(name => JsonEncodedText.Encode(name))
        {
            Put<int>((writer, name, value) => writer.WriteNumber(name, value));
            Put<long>((writer, name, value) => writer.WriteNumber(name, value));
            Put<double>((writer, name, value) => writer.WriteNumber(name, value));
            Put<decimal>((writer, name, value) => writer.WriteNumber(name, value));
            Put<bool>((writer, name, value) => writer.WriteBoolean(name, value));
            Put<Guid>((writer, name, value) => writer.WriteString(name, value));
            Put<DateTime>((writer, name, value) => writer.WriteString(name, value));
            Put<string>((writer, name, value) => writer.WriteString(name, value));
            PutNull((writer, name) => writer.WriteNull(name));

            PutElement<int>((writer, value) => writer.WriteNumberValue(value));
            PutElement<long>((writer, value) => writer.WriteNumberValue(value));
            PutElement<double>((writer, value) => writer.WriteNumberValue(value));
            PutElement<decimal>((writer, value) => writer.WriteNumberValue(value));
            PutElement<bool>((writer, value) => writer.WriteBooleanValue(value));
            PutElement<Guid>((writer, value) => writer.WriteStringValue(value));
            PutElement<DateTime>((writer, value) => writer.WriteStringValue(value));
            PutElement<string>((writer, value) => writer.WriteStringValue(value));
            PutNullElement(writer => writer.WriteNullValue());

            Item(writer => writer.WriteStartObject(), writer => writer.WriteEndObject());
            Nested((writer, name) => writer.WriteStartObject(name), writer => writer.WriteEndObject());
            Collection((writer, name) => writer.WriteStartArray(name), writer => writer.WriteEndArray());
            Items(writer => writer.WriteStartArray(), writer => writer.WriteEndArray());
        }
    }

    public sealed class CsvLine
    {
        public List<string> Fields { get; } = [];

        public StringBuilder Text { get; } = new();
    }

    public sealed class CsvTarget : Target<CsvLine, string>
    {
        public CsvTarget()
            : base(name => name)
        {
            Put<int>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
            Put<long>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
            Put<double>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
            Put<decimal>((line, _, value) => line.Fields.Add(value.ToString(CultureInfo.InvariantCulture)));
            Put<DateTime>((line, _, value) => line.Fields.Add(value.ToString("s", CultureInfo.InvariantCulture)));
            Put<string>((line, _, value) => line.Fields.Add(Quoted(value)));
            PutNull((line, _) => line.Fields.Add(string.Empty));
            Item(_ => { }, End);
        }

        private static string Quoted(string value)
            => value.IndexOfAny([',', '"', '\n']) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";

        private static void End(CsvLine line)
        {
            line.Text.Append(string.Join(",", line.Fields)).Append('\n');
            line.Fields.Clear();
        }
    }

    public sealed class CsvText(CsvTarget target) : Output<CsvLine, string, string>(target)
    {
        protected override string Write(Writable<CsvLine> items)
        {
            CsvLine line = new();
            items.WriteTo(line);
            return line.Text.ToString();
        }

        protected override async Task<string> WriteAsync(Writable<CsvLine> items, CancellationToken cancellationToken)
        {
            CsvLine line = new();
            await items.WriteToAsync(line, cancellationToken);
            return line.Text.ToString();
        }
    }

    public sealed class Cursor
    {
        private readonly Stack<object> _open = new();

        public object? Result { get; private set; }

        public void Value(string? name, object? value)
        {
            if (_open.Count == 0)
            {
                Result = value;
            }
            else if (_open.Peek() is Dictionary<string, object?> dictionary)
            {
                dictionary[name!] = value;
            }
            else
            {
                ((List<object?>)_open.Peek()).Add(value);
            }
        }

        public void Begin(string? name, object container)
        {
            Value(name, container);
            _open.Push(container);
        }

        public void End() => _open.Pop();
    }

    public sealed class DictionaryTarget : Target<Cursor, string>
    {
        public DictionaryTarget()
            : base(name => name)
        {
            Put<object>((cursor, name, value) => cursor.Value(name, value));
            PutNull((cursor, name) => cursor.Value(name, null));
            PutElement<object>((cursor, value) => cursor.Value(null, value));
            PutNullElement(cursor => cursor.Value(null, null));
            Item(cursor => cursor.Begin(null, new Dictionary<string, object?>()), cursor => cursor.End());
            Nested((cursor, name) => cursor.Begin(name, new Dictionary<string, object?>()), cursor => cursor.End());
            Collection((cursor, name) => cursor.Begin(name, new List<object?>()), cursor => cursor.End());
            Items(cursor => cursor.Begin(null, new List<object?>()), cursor => cursor.End());
        }
    }

    public class Animal
    {
        public string? Name { get; set; }
    }

    public sealed class Dog : Animal
    {
        public string? Bark { get; set; }
    }

    public sealed class Kennel
    {
        public Animal? Resident { get; set; }
    }

    public readonly record struct Celsius(double Degrees);

    public sealed class Reading
    {
        public Celsius Outside { get; set; }
    }

    public enum Status
    {
        Open = 1,
        Closed = 2,
    }

    public sealed class Ticket
    {
        public Status Status { get; set; }
    }

    public sealed class Flagged
    {
        public bool Active { get; set; }
    }

    public sealed class Mixed
    {
        public object? Value { get; set; }
    }

    public sealed class Tags
    {
        public Dictionary<string, int> Counts { get; set; } = [];
    }

    public sealed class Node
    {
        public Node? Next { get; set; }
    }

    public sealed class Badge(int id, string label)
    {
        public int Id => id;

        public string Label => label;
    }

    public sealed class BadgeSource : Source<Badge>
    {
        protected override IReadOnlyList<string>? Names => ["Id", "Label"];

        protected override SourceValue<Badge>? Find(IReadOnlyList<string> names) => names[0] switch
        {
            "Id" => Of(static badge => badge.Id, "The id"),
            "Label" => Of(static badge => badge.Label, "The label"),
            _ => null,
        };
    }

    static TargetDocumentationTests()
    {
        Mapper.AddConversion<Celsius, double>(static celsius => celsius.Degrees);
        Mapper.AddSource(new BadgeSource());
    }

    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public TargetDocumentationTests()
    {
        _connection.Open();
        Execute("create table Item (Id integer, Name text, Price real)");
        Execute("insert into Item values (1, 'Anvil', 2.5), (2, null, 4), (3, 'Rope', 0.5)");
    }

    public void Dispose() => _connection.Dispose();

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string Text(Action<Utf8JsonWriter> write)
    {
        using MemoryStream stream = new();

        using (Utf8JsonWriter writer = new(stream))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static Order Sample() => new()
    {
        Id = 7,
        Customer = "Ada",
        Address = new Address { City = "London", Street = "Main St" },
        Total = 25.5m,
        Lines = [new Line { Product = "Anvil", Quantity = 2 }, new Line { Product = "Rope", Quantity = 1 }],
    };

    private const string SampleJson =
        """{"Id":7,"Customer":"Ada","Address":{"City":"London","Street":"Main St"},"Total":25.5,"Placed":null,"Lines":[{"Product":"Anvil","Quantity":2},{"Product":"Rope","Quantity":1}]}""";

    [Fact]
    public void TheJsonTargetWritesAnOrder()
    {
        Order order = Sample();
        JsonTarget json = new();

        using MemoryStream stream = new();

        using (Utf8JsonWriter writer = new(stream))
        {
            Mapper.Write(order, json.To(writer));
        }

        string text = Encoding.UTF8.GetString(stream.ToArray());

        Assert.Equal(SampleJson, text);
    }

    [Fact]
    public void TheJsonTargetWritesManyOrdersAsAnArray()
    {
        JsonTarget json = new();
        List<Order> orders = [Sample(), new Order { Id = 8 }];

        Assert.Equal(
            "[" + SampleJson + """,{"Id":8,"Customer":null,"Address":null,"Total":0,"Placed":null,"Lines":[]}]""",
            Text(writer => Mapper.WriteAll(orders, json.To(writer))));
    }

    [Fact]
    public void TheJsonTargetWritesASingleValueAndASequence()
    {
        JsonTarget json = new();

        Assert.Equal("5", Text(writer => Mapper.Write(5, json.To(writer))));
        Assert.Equal("""["a",null]""", Text(writer => Mapper.Write(new List<string?> { "a", null }, json.To(writer))));
    }

    [Fact]
    public void TheNamesAreTheSourcesAndNothingIsLeftOutByTheJsonTarget()
    {
        JsonTarget json = new();

        Assert.Equal(["Id", "Customer", "Address", "Total", "Placed", "Lines"], json.Names<Order>());
        Assert.Empty(json.Unwritten<Order>());
    }

    [Fact]
    public void TheCsvTargetWritesALineAndFlattensTheAddress()
    {
        CsvTarget csv = new();
        CsvLine line = new();

        Mapper.Write(Sample(), csv.To(line));
        Mapper.Write(new Order { Id = 8, Customer = "Smith, J" }, csv.To(line));

        Assert.Equal("7,Ada,London,Main St,25.5,\n8,\"Smith, J\",,,0,\n", line.Text.ToString());
        Assert.Equal(["Id", "Customer", "AddressCity", "AddressStreet", "Total", "Placed"], csv.Names<Order>());
        Assert.Equal(["Order.Lines"], csv.Unwritten<Order>());
        Assert.Equal("Id,Customer,AddressCity,AddressStreet,Total,Placed", string.Join(",", csv.Names<Order>()));
    }

    [Fact]
    public void TheCsvTargetWritesManyOrdersAsLines()
    {
        CsvTarget csv = new();
        CsvLine line = new();

        Mapper.WriteAll(new List<Order> { Sample(), new Order { Id = 8 } }, csv.To(line));

        Assert.Equal("7,Ada,London,Main St,25.5,\n8,,,,0,\n", line.Text.ToString());
    }

    [Fact]
    public async Task AnOutputOfYourOwnMakesTheWriterAndGivesTheText()
    {
        CsvText output = new(new CsvTarget());
        List<Order> orders = [Sample(), new Order { Id = 8 }];
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name, Price from Item order by Id";
        using DbDataReader reader = command.ExecuteReader();

        string one = Mapper.Write(Sample(), output);
        string many = Mapper.WriteAll(orders, output);
        string awaited = await Mapper.WriteAllAsync(reader, output, CancellationToken.None);

        Assert.Equal("7,Ada,London,Main St,25.5,\n", one);
        Assert.Equal("7,Ada,London,Main St,25.5,\n8,,,,0,\n", many);
        Assert.Equal("1,Anvil,2.5\n2,,4\n3,Rope,0.5\n", awaited);
    }

    [Fact]
    public async Task OneOutputServesManyCallsOnManyThreads()
    {
        CsvText output = new(new CsvTarget());

        string[] texts = await Task.WhenAll(Enumerable.Range(0, 32).Select(id => Task.Run(() =>
        {
            string last = "";

            for (int call = 0; call < 200; call++)
            {
                last = Mapper.Write(new Order { Id = id }, output);
            }

            return last;
        })));

        Assert.Equal(Enumerable.Range(0, 32).Select(id => $"{id},,,,0,\n"), texts);
    }

    [Fact]
    public void AnOutputOfYourOwnIsNotHandedAWritableThatOutlivesTheCall()
    {
        List<Writable<CsvLine>> kept = [];
        KeepingOutput output = new(new CsvTarget(), kept);

        Mapper.Write(Sample(), output);
        Mapper.Write(new Order { Id = 8 }, output);

        // The engine uses the one object again: the first call's writable is the second call's.
        Assert.Equal(2, kept.Count);
        Assert.Same(kept[0], kept[1]);
    }

    private sealed class KeepingOutput(CsvTarget target, List<Writable<CsvLine>> kept) : Output<CsvLine, string, long>(target)
    {
        protected override long Write(Writable<CsvLine> items)
        {
            kept.Add(items);
            return items.WriteTo(new CsvLine());
        }

        protected override Task<long> WriteAsync(Writable<CsvLine> items, CancellationToken cancellationToken)
            => items.WriteToAsync(new CsvLine(), cancellationToken);
    }

    [Fact]
    public void TheDictionaryTargetMakesDictionariesAndLists()
    {
        DictionaryTarget dictionaries = new();
        Cursor cursor = new();

        Mapper.Write(Sample(), dictionaries.To(cursor));

        Dictionary<string, object?> values = (Dictionary<string, object?>)cursor.Result!;
        Dictionary<string, object?> address = (Dictionary<string, object?>)values["Address"]!;
        List<object?> lines = (List<object?>)values["Lines"]!;

        Assert.Equal(7, values["Id"]);
        Assert.Equal("London", address["City"]);
        Assert.Equal(2, lines.Count);
        Assert.Equal("Rope", ((Dictionary<string, object?>)lines[1]!)["Product"]);
        Assert.Null(values["Placed"]);
    }

    [Fact]
    public void AMemberDeclaredAsObjectIsGivenToThePutForObjectAsItIs()
    {
        Cursor cursor = new();
        Line inner = new() { Product = "Anvil" };

        Mapper.Write(new Mixed { Value = inner }, new DictionaryTarget().To(cursor));

        Assert.Same(inner, ((Dictionary<string, object?>)cursor.Result!)["Value"]);
    }

    [Fact]
    public void AMemberDeclaredAsObjectIsWrittenAsTheClassItIsWithoutAPutForObject()
    {
        JsonTarget json = new();

        Assert.Equal("""{"Value":{"Product":"Anvil","Quantity":2}}""", Text(writer => Mapper.Write(new Mixed { Value = new Line { Product = "Anvil", Quantity = 2 } }, json.To(writer))));
        Assert.Equal("""{"Value":5}""", Text(writer => Mapper.Write(new Mixed { Value = 5 }, json.To(writer))));
        Assert.Equal("""{"Value":null}""", Text(writer => Mapper.Write(new Mixed { Value = DBNull.Value }, json.To(writer))));
    }

    [Fact]
    public void AMemberIsWrittenAsItsDeclaredClass()
    {
        JsonTarget json = new();

        Assert.Equal("""{"Resident":{"Name":"Rex"}}""", Text(writer => Mapper.Write(new Kennel { Resident = new Dog { Name = "Rex", Bark = "loud" } }, json.To(writer))));
    }

    [Fact]
    public void AnItemDeclaredAsObjectIsWrittenAsItsClassAlsoByATargetWithAPutForObject()
    {
        Cursor declared = new();
        Cursor asObject = new();

        Mapper.Write(Sample(), new DictionaryTarget().To(declared));
        Mapper.Write((object)Sample(), new DictionaryTarget().To(asObject));

        Assert.Equal(
            ((Dictionary<string, object?>)declared.Result!).Keys,
            ((Dictionary<string, object?>)asObject.Result!).Keys);
        Assert.IsType<Dictionary<string, object?>>(((Dictionary<string, object?>)asObject.Result!)["Address"]);
    }

    [Fact]
    public void ADictionaryIsAnObjectOfItsEntries()
    {
        JsonTarget json = new();

        Assert.Equal("""{"Counts":{"a":1,"b":2}}""", Text(writer => Mapper.Write(new Tags { Counts = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 } }, json.To(writer))));
        Assert.Equal("""{"x":true}""", Text(writer => Mapper.Write(new Dictionary<string, bool> { ["x"] = true }, json.To(writer))));
    }

    private sealed class NumbersFirst : Target<StringBuilder, string>
    {
        public NumbersFirst()
            : base(name => name)
        {
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
            Put<string>((writer, name, value) => writer.Append(name).Append("='").Append(value).Append("';"));
        }
    }

    private sealed class TextFirst : Target<StringBuilder, string>
    {
        public TextFirst()
            : base(name => name)
        {
            Put<string>((writer, name, value) => writer.Append(name).Append("='").Append(value).Append("';"));
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
        }
    }

    [Fact]
    public void TheOrderOfRegistrationDecidesWhetherAnEnumIsANumberOrItsName()
    {
        StringBuilder numbers = new();
        StringBuilder text = new();

        Mapper.Write(new Ticket { Status = Status.Closed }, new NumbersFirst().To(numbers));
        Mapper.Write(new Ticket { Status = Status.Closed }, new TextFirst().To(text));

        Assert.Equal("Status=2;", numbers.ToString());
        Assert.Equal("Status='Closed';", text.ToString());
    }

    [Fact]
    public void AConversionRegisteredWithTheEngineIsAppliedBeforeAPut()
    {
        JsonTarget json = new();

        Assert.Equal("""{"Outside":21.5}""", Text(writer => Mapper.Write(new Reading { Outside = new Celsius(21.5) }, json.To(writer))));
    }

    private sealed class IntsOnly : Target<StringBuilder, string>
    {
        public IntsOnly()
            : base(name => name)
        {
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
        }
    }

    [Fact]
    public void AValueNoPutTakesFailsWhenTheMethodIsCompiled()
    {
        IntsOnly target = new();

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper.Write(new Flagged { Active = true }, target.To(new StringBuilder())));

        Assert.Equal(
            "Flagged.Active cannot be written by IntsOnly: it has no Put for Boolean, and none that takes one without loss.",
            error.Message);
    }

    [Fact]
    public void AValueTypeIsTextWhereThereIsAPutForText()
    {
        CsvLine line = new();

        Mapper.Write(new Flagged { Active = true }, new CsvTarget().To(line));

        Assert.Equal("True\n", line.Text.ToString());
    }

    [Fact]
    public void ARegistrationReplacesTheEarlierOneForTheSameType()
    {
        StringBuilder writer = new();

        Mapper.Write(new Line { Product = "x", Quantity = 3 }, new Replacing().To(writer));

        Assert.Equal("Product=x;Quantity=3 (second);", writer.ToString());
    }

    private sealed class Replacing : Target<StringBuilder, string>
    {
        public Replacing()
            : base(name => name)
        {
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(" (first);"));
            Put<string>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(" (second);"));
        }
    }

    [Fact]
    public void AGraphWithACycleCannotBeWritten()
    {
        Node node = new();
        node.Next = node;

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => Mapper.Write(node, new DictionaryTarget().To(new Cursor())));

        Assert.Equal("The objects are nested too deep to write. A graph with a cycle cannot be written.", error.Message);
    }

    [Fact]
    public void ARegistrationAfterAMethodWasCompiledIsRefused()
    {
        Late target = new();

        Mapper.Write(new Line { Product = "x" }, target.To(new StringBuilder()));

        Assert.Throws<InvalidOperationException>(target.Register);
    }

    private sealed class Late : Target<StringBuilder, string>
    {
        public Late()
            : base(name => name)
        {
            Put<string>((writer, name, value) => writer.Append(value));
            Put<int>((writer, name, value) => writer.Append(value));
        }

        public void Register() => Put<long>((writer, name, value) => writer.Append(value));
    }

    [Fact]
    public void AMethodForALoopOfOnesOwnWritesWhatWriteWrites()
    {
        JsonTarget json = new();
        List<Order> orders = [Sample(), Sample()];

        string text = Text(writer =>
        {
            Action<Order, Utf8JsonWriter> write = json.For<Order>();

            writer.WriteStartArray();

            foreach (Order order in orders)
            {
                write(order, writer);
            }

            writer.WriteEndArray();
        });

        Assert.Equal("[" + SampleJson + "," + SampleJson + "]", text);
        Assert.Same(json.For<Order>(), json.For<Order>());
    }

    [Fact]
    public void AQueryIsStreamedToJson()
    {
        JsonTarget json = new();
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name, Price from Item order by Id";
        using DbDataReader reader = command.ExecuteReader();

        Assert.Equal(
            """[{"Id":1,"Name":"Anvil","Price":2.5},{"Id":2,"Name":null,"Price":4},{"Id":3,"Name":"Rope","Price":0.5}]""",
            Text(writer => Mapper.WriteAll(reader, json.To(writer))));
    }

    [Fact]
    public void TheRowAReaderIsOnIsOneItem()
    {
        JsonTarget json = new();
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name, Price from Item order by Id";
        using DbDataReader reader = command.ExecuteReader();

        Assert.True(reader.Read());
        Assert.Equal("""{"Id":1,"Name":"Anvil","Price":2.5}""", Text(writer => Mapper.Write(reader, json.To(writer))));
        Assert.Equal(["Id", "Name", "Price"], json.Names(reader));
    }

    [Fact]
    public void AMethodForTheShapeOfAReaderIsLookedUpOnce()
    {
        JsonTarget json = new();
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = "select Id, Name from Item order by Id";
        using DbDataReader reader = command.ExecuteReader();

        string text = Text(writer =>
        {
            Action<DbDataReader, Utf8JsonWriter> write = json.For(reader);

            writer.WriteStartArray();

            while (reader.Read())
            {
                write(reader, writer);
            }

            writer.WriteEndArray();
        });

        Assert.Equal("""[{"Id":1,"Name":"Anvil"},{"Id":2,"Name":null},{"Id":3,"Name":"Rope"}]""", text);
    }

    [Fact]
    public void ATableAndItsRowsAreWritten()
    {
        JsonTarget json = new();
        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Name", typeof(string));
        table.Rows.Add(1, "Anvil");
        table.Rows.Add(2, DBNull.Value);

        Assert.Equal("""[{"Id":1,"Name":"Anvil"},{"Id":2,"Name":null}]""", Text(writer => Mapper.WriteAll(table, json.To(writer))));
        Assert.Equal("""{"Id":2,"Name":null}""", Text(writer => Mapper.Write(table.Rows[1], json.To(writer))));
    }

    [Fact]
    public void ACsvFileIsWrittenAsJson()
    {
        JsonTarget json = new();
        using MemoryStream stream = new(Encoding.UTF8.GetBytes("Id,Name\n1,Anvil\n2,\n"));
        using CsvReader csv = Csv.From(stream).Open();

        Assert.Equal("""[{"Id":"1","Name":"Anvil"},{"Id":"2","Name":null}]""", Text(writer => Mapper.WriteAll(csv, json.To(writer))));
    }

    [Fact]
    public void ALineOfAUserSourceIsWrittenValueByValue()
    {
        SourceDocumentationTests.NamedLineSource people = new(new Field("Id", 0, 4), new Field("Name", 4, 12), new Field("Born", 16, 10), new Field("Score", 26, 8));
        JsonTarget json = new();
        CsvTarget csv = new();
        CsvLine line = new();
        string ada = "42  Ada         1815-12-10123.5   ";

        Assert.Equal("""{"Id":"42","Name":"Ada","Born":"1815-12-10","Score":"123.5"}""", Text(writer => Mapper.Write(people.Item(ada), json.To(writer))));

        Mapper.WriteAll(people.Items([ada, ada]), csv.To(line));

        Assert.Equal("42,Ada,1815-12-10,123.5\n42,Ada,1815-12-10,123.5\n", line.Text.ToString());
        Assert.Equal("""[{"Id":"42","Name":"Ada","Born":"1815-12-10","Score":"123.5"}]""", Text(writer => Mapper.WriteAll(people.Items([ada]), json.To(writer))));

        Action<string, Utf8JsonWriter> write = people.For(json);

        Assert.Equal("""{"Id":"42","Name":"Ada","Born":"1815-12-10","Score":"123.5"}""", Text(writer => write(ada, writer)));
    }

    [Fact]
    public void ASourceWithoutNamesCannotBeWritten()
    {
        SourceDocumentationTests.LineSource people = new(new Field("Id", 0, 4));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => people.For(new JsonTarget()));

        Assert.Equal(
            "the line's fields are not known before an item is read, so JsonTarget cannot write them. Give the source its Names.",
            error.Message);
    }

    [Fact]
    public void AnItemOfARegisteredSourceIsWrittenThroughTheTarget()
    {
        JsonTarget json = new();

        Assert.Equal("""{"Id":3,"Label":"Visitor"}""", Text(writer => Mapper.Write(new Badge(3, "Visitor"), json.To(writer))));
        Assert.Equal("""[{"Id":3,"Label":"Visitor"}]""", Text(writer => Mapper.WriteAll(new List<Badge> { new(3, "Visitor") }, json.To(writer))));
    }

    /// <summary>The one-line example of each registration, in one target.</summary>
    private sealed class Registrations : Target<Utf8JsonWriter, JsonEncodedText>
    {
        public Registrations()
            : base(name => JsonEncodedText.Encode(name))
        {
            Put<int>((writer, name, value) => writer.WriteNumber(name, value));
            PutNull((writer, name) => writer.WriteNull(name));
            PutElement<int>((writer, value) => writer.WriteNumberValue(value));
            PutNullElement(writer => writer.WriteNullValue());
            Item(writer => writer.WriteStartObject(), writer => writer.WriteEndObject());
            Nested((writer, name) => writer.WriteStartObject(name), writer => writer.WriteEndObject());
            Collection((writer, name) => writer.WriteStartArray(name), writer => writer.WriteEndArray());
            Items(writer => writer.WriteStartArray(), writer => writer.WriteEndArray());
        }
    }

    private sealed class Odd
    {
        public int N { get; set; }

        public Odd? Inner { get; set; }

        public List<int?> Numbers { get; set; } = [];
    }

    [Fact]
    public void EachRegistrationExampleWritesWhatItSays()
    {
        Registrations target = new();
        Odd odd = new() { N = 1, Numbers = [2, null] };

        Assert.Equal("""{"N":1,"Inner":null,"Numbers":[2,null]}""", Text(writer => Mapper.Write(odd, target.To(writer))));
        Assert.Equal("""[1,2]""", Text(writer => Mapper.WriteAll(new[] { 1, 2 }, target.To(writer))));
    }

    private sealed class Wholes
    {
        public Uri? Link { get; set; }

        public Uri? Site { get; set; }

        public Version? Version { get; set; }

        public System.Net.IPAddress? Host { get; set; }

        public System.Numerics.BigInteger Big { get; set; }

        public Type? Kind { get; set; }

        public System.Globalization.CultureInfo? Culture { get; set; }

        public Uri? None { get; set; }
    }

    private static Wholes AWhole() => new()
    {
        Link = new Uri("a/b", UriKind.Relative),
        Site = new Uri("http://example.com"),
        Version = new Version(1, 2),
        Host = System.Net.IPAddress.Loopback,
        Big = System.Numerics.BigInteger.Parse("-123456789012345678901234567890", System.Globalization.CultureInfo.InvariantCulture),
        Kind = typeof(int),
        Culture = System.Globalization.CultureInfo.GetCultureInfo("nb-NO"),
    };

    /// <summary>Writes lines of names and texts, and has no put but the one for text.</summary>
    private sealed class TextLines : Target<List<string>, string>
    {
        public TextLines()
            : base(name => name)
        {
            Put<string>((lines, name, value) => lines.Add(name + "=" + value));
            PutElement<string>((lines, value) => lines.Add(value));
        }
    }

    /// <summary>Has a put for a number alone.</summary>
    private sealed class NumberLines : Target<List<string>, string>
    {
        public NumberLines()
            : base(name => name) => Put<int>((lines, name, value) => lines.Add(name + "=" + value));
    }

    [Fact]
    public void ATypeThatIsItsTextOrNoObjectOfMembersIsOneValue()
    {
        List<string> lines = [];
        Mapper.Write(AWhole(), new TextLines().To(lines));
        Assert.Equal(
            ["Link=a/b", "Site=http://example.com", "Version=1.2", "Host=127.0.0.1", "Big=-123456789012345678901234567890", "Kind=System.Int32", "Culture=nb-NO"],
            lines);
        Assert.Empty(new TextLines().Unwritten<Wholes>());

        lines.Clear();
        Mapper.Write(new Dictionary<string, object?> { ["a"] = new Uri("a/b", UriKind.Relative), ["b"] = typeof(int) }, new TextLines().To(lines));
        Mapper.WriteAll(new[] { new Uri("a/b", UriKind.Relative) }, new TextLines().To(lines));
        Assert.Equal(["a=a/b", "b=System.Int32", "a/b"], lines);

        // A put for object is given the value itself.
        Cursor cursor = new();
        Wholes whole = AWhole();
        Mapper.Write(whole, new DictionaryTarget().To(cursor));
        Dictionary<string, object?> values = (Dictionary<string, object?>)cursor.Result!;
        Assert.Same(whole.Link, values["Link"]);
        Assert.Same(typeof(int), values["Kind"]);
        Assert.Same(whole.Culture, values["Culture"]);
        Assert.Null(values["None"]);

        // A target with nothing for them writes the members it can.
        lines.Clear();
        Mapper.Write(new Versioned { V = new Version(1, 2) }, new NumberLines().To(lines));
        Assert.Equal(["VMajor=1", "VMinor=2", "VBuild=-1", "VRevision=-1"], lines.Take(4));
    }

    private sealed class Versioned
    {
        public Version? V { get; set; }
    }

    [Fact]
    public void ARowInADictionaryIsLeftOutAndListedAndOneInAnObjectIsLeftOut()
    {
        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(1);
        JsonTarget target = new();

        Assert.Equal("{}", Text(writer => Mapper.Write(new Dictionary<string, DataRow> { ["a"] = table.Rows[0] }, target.To(writer))));
        Assert.Equal(["DataRow"], target.Unwritten<Dictionary<string, DataRow>>());
        Assert.Equal("""{"Id":4}""", Text(writer => Mapper.Write(new { Id = 4, Thing = (object)table.Rows[0] }, target.To(writer))));
    }

    [Fact]
    public void ANullValueOfADictionaryIsTheNullPutUnderItsKey()
    {
        Dictionary<string, Address?> places = new() { ["a"] = new Address { City = "London" }, ["b"] = null };

        Assert.Equal("""{"a":{"City":"London","Street":null},"b":null}""", Text(writer => Mapper.Write(places, new JsonTarget().To(writer))));
    }
}
