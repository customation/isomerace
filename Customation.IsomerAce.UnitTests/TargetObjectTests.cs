using System.Globalization;

namespace Customation.IsomerAce.UnitTests;

/// <summary>
/// What a target writes for an object, rule by rule: which put a value goes to,
/// what a conversion changes, and what is left when nothing takes a value.
/// </summary>
public sealed class TargetObjectTests
{
    private static readonly Guid Key = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private sealed class Flat
    {
        public int Id { get; set; }

        public long Big { get; set; }

        public double Ratio { get; set; }

        public decimal Price { get; set; }

        public bool Ok { get; set; }

        public string? Name { get; set; }

        public Guid Key { get; set; }

        public DateTime When { get; set; }
    }

    private static Flat Sample() => new()
    {
        Id = 7,
        Big = 9_000_000_000,
        Ratio = 1.5,
        Price = 12.25m,
        Ok = true,
        Name = "Ada",
        Key = Key,
        When = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc),
    };

    private const string SampleJson =
        "{\"Id\":7,\"Big\":9000000000,\"Ratio\":1.5,\"Price\":12.25,\"Ok\":true,\"Name\":\"Ada\","
        + "\"Key\":\"00000000-0000-0000-0000-000000000001\",\"When\":\"2020-01-02T03:04:05Z\"}";

    [Fact]
    public void AValueIsWrittenByThePutForExactlyItsType()
    {
        Assert.Equal(SampleJson, new JsonTarget().Json(Sample()));
    }

    [Fact]
    public void ANameIsMadeByTheNameFunction()
    {
        string json = new JsonTarget(camel: true).Json(Sample());

        Assert.StartsWith("{\"id\":7,\"big\":9000000000,\"ratio\":1.5,", json);
    }

    [Fact]
    public void AMissingStringIsTheNullPut()
    {
        Flat flat = Sample();
        flat.Name = null;

        Assert.Contains("\"Name\":null,", new JsonTarget().Json(flat));
    }

    [Fact]
    public void WithoutANullPutAMissingValueIsLeftOut()
    {
        Flat flat = Sample();
        flat.Name = null;
        string json = new JsonTarget(leaves: JsonLeaves.Null).Json(flat);

        Assert.DoesNotContain("Name", json);
        Assert.Contains("\"Ok\":true,\"Key\"", json);
    }

    /// <summary>A type of this class's own: the conversions are registered for the whole process.</summary>
    private sealed class Weight(decimal grams)
    {
        public decimal Grams => grams;
    }

    private sealed class Load
    {
        public Weight? Cargo { get; set; }
    }

    /// <summary>Converts to text and to a number, both of which the JSON target has a put for.</summary>
    private sealed class Mass(double kilos)
    {
        public double Kilos => kilos;
    }

    private sealed class Scale
    {
        public Mass? Reading { get; set; }
    }

    static TargetObjectTests()
    {
        MapperConversions.Add<Weight, string>(weight => weight.Grams.ToString(CultureInfo.InvariantCulture) + "g");
        MapperConversions.Add<Mass, string>(mass => mass.Kilos.ToString(CultureInfo.InvariantCulture) + " kg");
        MapperConversions.Add<Mass, double>(mass => mass.Kilos);
    }

    [Fact]
    public void AConversionToATypeThereIsAPutForIsAppliedBeforeTheValueIsPut()
    {
        Assert.Equal("{\"Cargo\":\"12.5g\"}", new JsonTarget().Json(new Load { Cargo = new Weight(12.5m) }));
    }

    [Fact]
    public void ANullValueWithAConversionIsMissing()
    {
        Assert.Equal("{\"Cargo\":null}", new JsonTarget().Json(new Load()));
    }

    [Fact]
    public void WhenSeveralConversionsApplyTheFirstPutInRegistrationOrderIsTheOne()
    {
        // The JSON target registers double before string.
        Assert.Equal("{\"Reading\":2.5}", new JsonTarget().Json(new Scale { Reading = new Mass(2.5) }));
        Assert.Equal("{\"Reading\":\"2.5 kg\"}", new JsonTarget(textFirst: true).Json(new Scale { Reading = new Mass(2.5) }));
    }

    private sealed class Shorty
    {
        public short A { get; set; }
    }

    private sealed class Bytey
    {
        public byte A { get; set; }
    }

    private sealed class Floaty
    {
        public float A { get; set; }
    }

    private sealed class Uinty
    {
        public uint A { get; set; }
    }

    private sealed class Chary
    {
        public char A { get; set; }
    }

    private sealed class Booly
    {
        public bool A { get; set; }
    }

    private sealed class Guidy
    {
        public Guid A { get; set; }
    }

    private enum Status
    {
        Open = 1,
        Closed = 2,
    }

    private sealed class Stated
    {
        public Status A { get; set; }
    }

    [Fact]
    public void ANumberGoesToTheFirstPutOfAWiderNumber()
    {
        Assert.Equal("{A:int 7;}", new ChosenTarget("int", "string").Text(new Shorty { A = 7 }));
        Assert.Equal("{A:long 7;}", new ChosenTarget("long", "int").Text(new Shorty { A = 7 }));
    }

    [Fact]
    public void TheOrderOfRegistrationDecidesBetweenPutsThatTakeTheValue()
    {
        Assert.Equal("{A:ushort 200;}", new ChosenTarget("ushort", "short").Text(new Bytey { A = 200 }));
        Assert.Equal("{A:short 200;}", new ChosenTarget("short", "ushort").Text(new Bytey { A = 200 }));
    }

    [Fact]
    public void AFloatGoesToADoubleAndNeverToAnInt()
    {
        Assert.Equal("{A:double 1.5;}", new ChosenTarget("int", "double").Text(new Floaty { A = 1.5f }));
        Assert.Equal("{A:string 1.5;}", new ChosenTarget("int", "string").Text(new Floaty { A = 1.5f }));
    }

    [Fact]
    public void AnUnsignedNumberGoesToALongAndNotToAnInt()
    {
        Assert.Equal("{A:long 4000000000;}", new ChosenTarget("int", "long").Text(new Uinty { A = 4_000_000_000 }));
    }

    [Fact]
    public void ACharIsTextAndNeverANumber()
    {
        Assert.Equal("{A:string x;}", new ChosenTarget("int", "string").Text(new Chary { A = 'x' }));
    }

    [Fact]
    public void AnEnumIsANumberWhenNumbersAreRegisteredFirst()
    {
        Assert.Equal("{A:int 2;}", new ChosenTarget("int", "string").Text(new Stated { A = Status.Closed }));
    }

    [Fact]
    public void AnEnumIsItsNameWhenTextIsRegisteredFirst()
    {
        Assert.Equal("{A:string Closed;}", new ChosenTarget("string", "int").Text(new Stated { A = Status.Closed }));
    }

    [Fact]
    public void AnEnumIsAWiderNumberToo()
    {
        Assert.Equal("{A:long 2;}", new ChosenTarget("long").Text(new Stated { A = Status.Closed }));
    }

    [Fact]
    public void AValueNothingTakesGoesToThePutForObjectBoxed()
    {
        Assert.Equal("{A:object True;}", new ChosenTarget("object").Text(new Booly { A = true }));
    }

    [Fact]
    public void ATextPutTakesAnyValueTypeAsInvariantText()
    {
        Assert.Equal("{A:string 00000000-0000-0000-0000-000000000001;}", new ChosenTarget("string").Text(new Guidy { A = Key }));
    }

    [Fact]
    public void AValueNothingTakesIsAnErrorWhenTheMethodIsCompiled()
    {
        ChosenTarget target = new("int");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => target.Text(new Floaty { A = 1.5f }));

        Assert.Equal(
            "Floaty.A cannot be written by ChosenTarget: it has no Put for Single, and none that takes one without loss.",
            error.Message);
    }

    [Fact]
    public void ForAnItemWithoutANameTheErrorNamesPutElement()
    {
        ChosenTarget target = new("int");

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => target.Text(7L));

        Assert.Equal(
            "Int64 cannot be written by ChosenTarget: it has no PutElement for Int64, and none that takes one without loss.",
            error.Message);
    }

    [Fact]
    public void ASingleValueIsWrittenWithoutAName()
    {
        Assert.Equal("int 5;", new ChosenTarget("int").Text(5));
        Assert.Equal("5", new JsonTarget().Json(5));
        Assert.Equal("\"Ada\"", new JsonTarget().Json("Ada"));
    }

    [Fact]
    public void ANullSingleValueIsTheNullElement()
    {
        Assert.Equal("null", new JsonTarget().Json((string?)null));
        Assert.Equal("null", new JsonTarget().Json((int?)null));
        Assert.Equal("5", new JsonTarget().Json((int?)5));
    }

    private sealed class Levelled
    {
        public int? Level { get; set; }
    }

    [Fact]
    public void ANullableMemberWithAValueIsPutAsItsValue()
    {
        Assert.Equal("{\"Level\":5}", new JsonTarget().Json(new Levelled { Level = 5 }));
    }

    [Fact]
    public void ANullableMemberWithoutAValueIsMissing()
    {
        Assert.Equal("{\"Level\":null}", new JsonTarget().Json(new Levelled()));
    }

    [Fact]
    public void ANullItemIsTheNullElement()
    {
        Assert.Equal("null", new JsonTarget().Json<Flat?>(null));
    }

    [Fact]
    public void WithoutANullElementPutANullItemWritesNothing()
    {
        Assert.Equal(string.Empty, new CsvTarget().Lines<Flat?>(null));
        Assert.Equal(string.Empty, new JsonTarget(leaves: JsonLeaves.NullElement).Json<Flat?>(null));
    }

    public struct Point
    {
        public int X { get; set; }

        public int Y { get; set; }
    }

    [Fact]
    public void AStructIsWrittenAsAnObject()
    {
        Assert.Equal("{\"X\":3,\"Y\":4}", new JsonTarget().Json(new Point { X = 3, Y = 4 }));
    }

    [Fact]
    public void ANullableStructItemIsWrittenAsItsValueOrAsNull()
    {
        Assert.Equal("{\"X\":3,\"Y\":4}", new JsonTarget().Json<Point?>(new Point { X = 3, Y = 4 }));
        Assert.Equal("null", new JsonTarget().Json<Point?>(null));
    }

    private sealed record Person(int Id, string Name);

    [Fact]
    public void ARecordIsWrittenByItsProperties()
    {
        Assert.Equal("{\"Id\":1,\"Name\":\"Ada\"}", new JsonTarget().Json(new Person(1, "Ada")));
    }

    private sealed class Fielded
    {
        public int A;

        public string? B;
    }

    [Fact]
    public void PublicFieldsAreWrittenToo()
    {
        Assert.Equal("{\"A\":1,\"B\":\"x\"}", new JsonTarget().Json(new Fielded { A = 1, B = "x" }));
    }

    [Fact]
    public void ForGivesTheSameMethodEachTime()
    {
        JsonTarget target = new();

        Assert.Same(target.For<Flat>(), target.For<Flat>());
        Assert.Same(target.For<Flat>(), target.For(Sample()));
    }

    [Fact]
    public void TheMethodForALoopWritesWhatWriteWrites()
    {
        JsonTarget target = new();
        Action<Flat, System.Text.Json.Utf8JsonWriter> write = target.For<Flat>();

        Assert.Equal(SampleJson, JsonTarget.Text(writer => write(Sample(), writer)));
    }

    [Fact]
    public void NamesAreTheSourcesNamesInOrderBeforeTheNameFunction()
    {
        Assert.Equal(["Id", "Big", "Ratio", "Price", "Ok", "Name", "Key", "When"], new JsonTarget(camel: true).Names<Flat>());
    }

    [Fact]
    public void NothingIsLeftOutWhenEverythingCanBeWritten()
    {
        Assert.Empty(new JsonTarget().Unwritten<Flat>());
    }

    [Fact]
    public void ASingleValueHasNoNames()
    {
        Assert.Empty(new JsonTarget().Names<int>());
        Assert.Empty(new JsonTarget().Names<List<int>>());
        Assert.Empty(new JsonTarget().Unwritten<int>());
    }

    [Fact]
    public void TheSampleOverloadsAnswerForATypeThatSaysWhatItHoldsWithoutLookingAtTheSample()
    {
        JsonTarget target = new();

        Assert.Equal(target.Names<Flat>(), target.Names<Flat?>(null));
        Assert.Equal(target.Unwritten<Flat>(), target.Unwritten<Flat?>(null));
    }

    private sealed class Repeating : Target<System.Text.StringBuilder, string>
    {
        public Repeating()
            : base(name => name)
        {
            Put<int>((writer, name, value) => writer.Append(name).Append("=first ").Append(value).Append(';'));
            Put<string>((writer, name, value) => writer.Append(name).Append("=text ").Append(value).Append(';'));
            Put<int>((writer, name, value) => writer.Append(name).Append("=second ").Append(value).Append(';'));
        }

        public void Late() => Put<long>((writer, name, value) => writer.Append(value));

        public void RegisterNullPut() => Put<int>(null!);

        public void RegisterNullPutNull() => PutNull(null!);

        public void RegisterNullPutElement() => PutElement<int>(null!);

        public void RegisterNullPutNullElement() => PutNullElement(null!);

        public void RegisterNullItem() => Item(null!, writer => { });

        public void RegisterNullNested() => Nested((writer, name) => { }, null!);

        public void RegisterNullCollection() => Collection(null!, writer => { });

        public void RegisterNullItems() => Items(writer => { }, null!);

        public string Text<T>(T item)
        {
            System.Text.StringBuilder writer = new();
            Write(item, writer);
            return writer.ToString();
        }
    }

    [Fact]
    public void ALaterPutForTheSameTypeReplacesTheEarlierOne()
    {
        Assert.Equal("Id=second 4;Name=text x;", new Repeating().Text(new Person(4, "x")));
    }

    [Fact]
    public void ARegistrationAfterAMethodWasCompiledIsRefused()
    {
        Repeating target = new();
        target.Text(new Person(1, "a"));

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(target.Late);

        Assert.Contains("register in the constructor", error.Message);
    }

    [Fact]
    public void EveryRegistrationRefusesANullDelegate()
    {
        Assert.All(
            new Action<Repeating>[]
            {
                target => target.RegisterNullPut(),
                target => target.RegisterNullPutNull(),
                target => target.RegisterNullPutElement(),
                target => target.RegisterNullPutNullElement(),
                target => target.RegisterNullItem(),
                target => target.RegisterNullNested(),
                target => target.RegisterNullCollection(),
                target => target.RegisterNullItems(),
            },
            register => Assert.Throws<ArgumentNullException>(() => register(new Repeating())));
    }

    [Fact]
    public void ANullNameFunctionIsRefused()
    {
        Assert.Throws<ArgumentNullException>(() => new NoName());
    }

    private sealed class NoName : Target<System.Text.StringBuilder, string>
    {
        public NoName()
            : base(null!)
        {
        }
    }
}
