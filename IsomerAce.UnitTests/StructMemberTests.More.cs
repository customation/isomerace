using System.Data;
using System.Net;
using IsomerAce.Data;
using Microsoft.Data.Sqlite;

namespace IsomerAce.UnitTests;

public sealed partial class StructMemberTests
{
    public struct Spot
    {
        public string? City { get; set; }
        public int Zip { get; set; }
    }

    public record Town(string? City, int Zip);

    public readonly record struct Pin(string? City, int Zip);

    public class Settled
    {
        public Settled(string city) => City = city ?? throw new ArgumentNullException(nameof(city));

        public string City { get; }
    }

    /// <summary>What the members below are flat in: a value for each, or null.</summary>
    public class Flat
    {
        public int Id { get; set; }
        public string? PlaceCity { get; set; }
        public int? PlaceZip { get; set; }
    }

    public class FlatCity
    {
        public int Id { get; set; }
        public string? PlaceCity { get; set; }
    }

    public class Placed<T>
    {
        public int Id { get; set; }
        public T? Place { get; set; }
    }

    private static T Project<T>(Flat from)
        where T : class
        => Assert.Single(Mapper<T>.Project(new[] { from }.AsQueryable()));

    [Fact]
    public void AMemberThatNothingIsThereForStaysNullFromAnObjectToo()
    {
        Flat none = new() { Id = 1 };

        Assert.Null(Mapper<Placed<Spot?>>.Map(none).Place);
        Assert.Null(Mapper<Placed<Pin?>>.Map(none).Place);
        Assert.Null(Mapper<Placed<Town>>.Map(none).Place);
        Assert.Null(Mapper<Placed<Settled>>.Map(none).Place);

        Flat some = new() { Id = 1, PlaceCity = "Oslo" };
        Assert.Equal(("Oslo", 0), (Mapper<Placed<Spot?>>.Map(some).Place!.Value.City, Mapper<Placed<Spot?>>.Map(some).Place!.Value.Zip));
        Assert.Equal(new Pin("Oslo", 0), Mapper<Placed<Pin?>>.Map(some).Place);
        Assert.Equal(new Town("Oslo", 0), Mapper<Placed<Town>>.Map(some).Place);
        Assert.Equal("Oslo", Mapper<Placed<Settled>>.Map(some).Place!.City);
    }

    [Fact]
    public void AMemberThatNothingIsThereForStaysNullInAQueryToo()
    {
        Flat none = new() { Id = 1 };

        Assert.Null(Project<Placed<Spot?>>(none).Place);
        Assert.Null(Project<Placed<Pin?>>(none).Place);
        Assert.Null(Project<Placed<Town>>(none).Place);
        Assert.Equal(new Pin("Oslo", 0), Project<Placed<Pin?>>(new() { PlaceCity = "Oslo" }).Place);
    }

    public class Started
    {
        public int Id { get; set; }
        public Spot Place { get; set; } = new() { City = "default", Zip = 99 };
    }

    [Fact]
    public void AStructKeepsWhatTheSourceDoesNotHave()
    {
        Placed<Spot> filled = new() { Place = new() { City = "keep", Zip = 77 } };
        Mapper<Placed<Spot>>.Map(new FlatCity { Id = 2, PlaceCity = "new" }, filled);
        Assert.Equal((2, "new", 77), (filled.Id, filled.Place.City, filled.Place.Zip));

        Started mapped = Mapper<Started>.Map(new FlatCity { PlaceCity = "new" });
        Assert.Equal(("new", 99), (mapped.Place.City, mapped.Place.Zip));

        Started read = Mapper<Started>.Map(Row(("Id", 1), ("PlaceCity", "new")));
        Assert.Equal(("new", 99), (read.Place.City, read.Place.Zip));

        Started empty = Mapper<Started>.Map(Row(("Id", 1), ("PlaceCity", null)));
        Assert.Equal(("default", 99), (empty.Place.City, empty.Place.Zip));
    }

    public struct Period
    {
        public DateTime Start { get; set; }
        public DateTime End { get; set; }
        public readonly TimeSpan Length => End - Start;
    }

    public readonly record struct Heat(double Celsius)
    {
        public double Fahrenheit => (Celsius * 9 / 5) + 32;
    }

    public class Measured
    {
        public int Id { get; set; }
        public ReadOnlyMemory<byte> Body { get; set; }
        public System.Drawing.Color Color { get; set; }
        public Period Period { get; set; }
        public Heat Heat { get; set; }
    }

    [Fact]
    public void AColumnOfWhatAStructComputesIsNoReasonToRefuseTheRow()
    {
        Measured read = Mapper<Measured>.Map(Row(("Id", 5), ("body_length", 3), ("color_name", "Red"), ("period_length", "x"), ("heat_fahrenheit", 41.9)));

        Assert.Equal(5, read.Id);
        Assert.Equal((0, default, default(Period), default(Heat)), (read.Body.Length, read.Color, read.Period, read.Heat));
        Assert.Equal(new Heat(5.5), Mapper<Measured>.Map(Row(("Id", 5), ("heat_celsius", 5.5), ("heat_fahrenheit", 41.9))).Heat);
    }

    public record Driver(string Name, int Age, Uri? Site);

    public record Ride(int Id, Driver? Driver);

    [Fact]
    public void AClassOnlyItsConstructorMakesIsMadeOfTheValuesThatAreThere()
    {
        Assert.Equal(new Ride(1, new Driver("Ada", 3, null)), Mapper<Ride>.Map(Row(("Id", 1), ("DriverName", "Ada"), ("DriverAge", 3))));
        Assert.Equal(new Ride(1, null), Mapper<Ride>.Map(Row(("Id", 1), ("DriverName", null), ("DriverAge", null))));
        Assert.Equal(new Town("Oslo", 0), Mapper<Placed<Town>>.Map(new FlatCity { PlaceCity = "Oslo" }).Place);
    }

    public struct Parsed
    {
        public string? City { get; set; }
        public int Zip { get; set; }
    }

    [Fact]
    public void AConversionFromTextDoesNotKeepAStructFromBeingPutTogether()
    {
        Mapper.AddConversion<string, Parsed>(static text => new Parsed { City = text });

        Assert.Equal("whole", Mapper<Placed<Parsed>>.Map(Row(("Id", 1), ("Place", "whole"))).Place.City);
        Parsed parts = Mapper<Placed<Parsed>>.Map(Row(("Id", 1), ("PlaceCity", "Oslo"), ("PlaceZip", 5))).Place;
        Assert.Equal(("Oslo", 5), (parts.City, parts.Zip));
    }

    public readonly record struct Stop(int Id, string? City);

    public struct Bay
    {
        public int Id { get; set; }
        public List<Stop> Stops { get; set; }
        public List<Stop> Marks { get; set; }
    }

    public class Route
    {
        public int Id { get; set; }
        public List<Stop> Stops { get; set; } = [];
        public List<Bay> Bays { get; set; } = [];
    }

    [Fact]
    public void AListOfStructsIsFolded()
    {
        (string, object?)[][] rows =
        [
            [("Id", 1), ("StopsId", 1), ("StopsCity", "Oslo")],
            [("Id", 1), ("StopsId", 2), ("StopsCity", "Bergen")],
            [("Id", 2), ("StopsId", null), ("StopsCity", null)],
        ];
        using DataTable table = Table(rows);
        List<Route> routes = Mapper<Route>.MapAll(table);

        Assert.Equal([1, 2], routes.Select(route => route.Id));
        Assert.Equal([new Stop(1, "Oslo"), new Stop(2, "Bergen")], routes[0].Stops);
        Assert.Empty(routes[1].Stops);
    }

    [Fact]
    public void AListInsideAStructOfAListIsFoldedByItsOwner()
    {
        (string, object?)[][] rows =
        [
            [("Id", 1), ("BaysId", 1), ("BaysStopsId", 1), ("BaysStopsCity", "a"), ("BaysMarksId", 1)],
            [("Id", 1), ("BaysId", 1), ("BaysStopsId", 1), ("BaysStopsCity", "a"), ("BaysMarksId", 2)],
            [("Id", 1), ("BaysId", 1), ("BaysStopsId", 2), ("BaysStopsCity", "b"), ("BaysMarksId", 1)],
            [("Id", 1), ("BaysId", 2), ("BaysStopsId", 1), ("BaysStopsCity", "c"), ("BaysMarksId", 1)],
        ];
        using DataTable table = Table(rows);
        Route route = Assert.Single(Mapper<Route>.MapAll(table));

        Assert.Equal([1, 2], route.Bays.Select(bay => bay.Id));
        Assert.Equal([new Stop(1, "a"), new Stop(2, "b")], route.Bays[0].Stops);
        Assert.Equal([new Stop(1, null), new Stop(2, null)], route.Bays[0].Marks);
        Assert.Equal([new Stop(1, "c")], route.Bays[1].Stops);
        Assert.Equal([new Stop(1, null)], route.Bays[1].Marks);
    }

    public class Host
    {
        public int Id { get; set; }
        public IPEndPoint? Listen { get; set; }
    }

    [Fact]
    public void AnEndpointIsReadBackFromJson()
    {
        Host host = new() { Id = 1, Listen = new IPEndPoint(IPAddress.Loopback, 80) };
        string json = Mapper.Write(host, IsomerAce.Json.Json.ToText());

        Assert.Equal(host.Listen, Mapper<Host>.Map(IsomerAce.Json.Json.From(json))!.Listen);
        Assert.Equal(host.Listen, Mapper<Host>.Map(Row(("Id", 1), ("ListenAddress", "127.0.0.1"), ("ListenPort", 80))).Listen);
        Assert.Equal(host.Listen, Mapper<Host>.Map(Row(("Id", 1), ("ListenAddress", 0x0100007FL), ("ListenPort", 80))).Listen);
    }

    public class Site2(string s) : Uri(s, UriKind.RelativeOrAbsolute);

    [Fact]
    public void ATypeThatIsItsTextIsMadeByItsConstructorOfAColumnItCannotBeReadFrom()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        connection.Open();

        Assert.Equal([IPAddress.Parse("10.0.0.1")], connection.Query<IPAddress>("select x'0A000001' as address"));
        Assert.Equal([IPAddress.Parse("1.0.0.0")], connection.Query<IPAddress>("select 1 as newAddress"));
        Assert.Equal([IPAddress.Parse("10.0.0.1")], connection.Query<IPAddress>("select '10.0.0.1' as address"));
        Assert.Equal(["http://x"], connection.Query<Site2>("select 'http://x' as s").Select(site => site.OriginalString));
        Assert.Equal([new System.Text.Rune('A')], connection.Query<System.Text.Rune>("select 65 as value"));

        using DataTable table = Table([("address", new byte[] { 10, 0, 0, 1 })]);
        Assert.Equal([IPAddress.Parse("10.0.0.1")], Mapper<IPAddress>.MapAll(table));
    }
}
