using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using IsomerAce.Data;

namespace IsomerAce.UnitTests;

/// <summary>
/// A constructor argument that the source has no value for gets the default its
/// parameter declares, and the type's default where it declares none. The same
/// for rows, objects, dictionaries and a source of one's own.
/// </summary>
public sealed class ConstructorDefaultTests
{
    public enum Mood
    {
        Calm = 0,
        Happy = 1,
        Sad = 2,
    }

    public enum Small : byte
    {
        None = 0,
        Few = 7,
    }

    [Flags]
    public enum Bits : long
    {
        None = 0,
        Low = 1,
        High = 1L << 40,
    }

    public readonly record struct Pair(int A, int B);

    /// <summary>One parameter for each kind of default the compiler writes down, after the one that every source has.</summary>
    public sealed record Defaults(
        int Id,
        int Number = 3,
        long? Big = 5,
        long Wide = -9_000_000_000,
        byte Octet = 200,
        short Shorter = -4,
        uint Unsigned = 4_000_000_000,
        ulong Largest = ulong.MaxValue,
        char Letter = 'x',
        bool Flag = true,
        float Single = 1.5f,
        double Ratio = 2.25,
        decimal Price = 12.34m,
        decimal? Maybe = 1.5m,
        string Text = "hello \u00e9",
        string? Nothing = null,
        string Empty = "",
        Mood Mood = Mood.Sad,
        Mood? Optional = Mood.Happy,
        Mood? NoMood = null,
        Small Tiny = Small.Few,
        Small? TinyOrNot = Small.Few,
        Bits Flags = Bits.Low | Bits.High,
        DateTime Stamp = default,
        DateTime? StampOrNot = null,
        TimeSpan Span = default,
        Guid Key = default,
        Pair Both = default,
        int? NumberOrNot = null);

    public sealed class Attributed(
        int id,
        [Optional, DateTimeConstant(630822816000000000L)] DateTime when,
        [Optional, DecimalConstant(2, 0, 0u, 0u, 1234u)] decimal amount,
        [Optional, DecimalConstant(1, 128, 0u, 0u, 55u)] decimal debt)
    {
        public int Id => id;

        public DateTime When => when;

        public decimal Amount => amount;

        public decimal Debt => debt;
    }

    /// <summary>What a source that probes each item can read: it has no way to read a struct of one's own from text.</summary>
    public sealed record Probed(
        int Id,
        int Number = 3,
        long? Big = 5,
        string Text = "hello",
        Mood Mood = Mood.Sad,
        Mood? Optional = Mood.Happy,
        decimal Price = 12.34m,
        DateTime Stamp = default);

    /// <summary>A parameter without a default gets the type's, as before.</summary>
    public sealed record Plain(int Id, string? Name, int Count, Mood Mood, int? Maybe);

    /// <summary>
    /// What a source of one's own reads: a bag of text values found by name. It knows its
    /// names up front, so a value that is not among them is missing when a method is compiled.
    /// </summary>
    private sealed class BagSource(params string[] keys) : Source<Dictionary<string, string>>
    {
        protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> names)
            => names.FirstOrDefault(name => keys.Contains(name, StringComparer.OrdinalIgnoreCase)) is { } key
                ? Try<string, string>(TryGet, key, $"Field '{key}'")
                : null;
    }

    /// <summary>The same, probing each item: every name is a candidate, and an item decides whether it has it.</summary>
    private sealed class ProbingSource : Source<Dictionary<string, string>>
    {
        public override bool PrefixedValues => false;

        protected override SourceValue<Dictionary<string, string>>? Find(IReadOnlyList<string> names)
            => Try<string, string>(TryGet, names[0], $"Field '{names[0]}'");
    }

    private static bool TryGet(Dictionary<string, string> item, string key, out string value)
        => item.TryGetValue(key, out value!);

    private static Dictionary<string, string> Item(params (string Key, string Value)[] values)
    {
        Dictionary<string, string> item = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string key, string value) in values)
        {
            item[key] = value;
        }

        return item;
    }

    public sealed class Idless
    {
        public int Id { get; set; }
    }

    private static DataTable IdTable()
    {
        DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(7);
        return table;
    }

    private static void AssertDeclared(Defaults made, int id)
    {
        Assert.Equal(id, made.Id);
        Assert.Equal(3, made.Number);
        Assert.Equal(5L, made.Big);
        Assert.Equal(-9_000_000_000, made.Wide);
        Assert.Equal((byte)200, made.Octet);
        Assert.Equal((short)-4, made.Shorter);
        Assert.Equal(4_000_000_000u, made.Unsigned);
        Assert.Equal(ulong.MaxValue, made.Largest);
        Assert.Equal('x', made.Letter);
        Assert.True(made.Flag);
        Assert.Equal(1.5f, made.Single);
        Assert.Equal(2.25, made.Ratio);
        Assert.Equal(12.34m, made.Price);
        Assert.Equal(1.5m, made.Maybe);
        Assert.Equal("hello \u00e9", made.Text);
        Assert.Null(made.Nothing);
        Assert.Equal("", made.Empty);
        Assert.Equal(Mood.Sad, made.Mood);
        Assert.Equal(Mood.Happy, made.Optional);
        Assert.Null(made.NoMood);
        Assert.Equal(Small.Few, made.Tiny);
        Assert.Equal(Small.Few, made.TinyOrNot);
        Assert.Equal(Bits.Low | Bits.High, made.Flags);
        Assert.Equal(default, made.Stamp);
        Assert.Null(made.StampOrNot);
        Assert.Equal(TimeSpan.Zero, made.Span);
        Assert.Equal(Guid.Empty, made.Key);
        Assert.Equal(default, made.Both);
        Assert.Null(made.NumberOrNot);
    }

    [Fact]
    public void ARowWithoutTheColumnsGetsEveryKindOfDeclaredDefault()
    {
        using DataTable table = IdTable();
        using DbDataReader reader = table.CreateDataReader();

        AssertDeclared(Mapper<Defaults>.MapAll(reader).Single(), 7);
        AssertDeclared(Mapper<Defaults>.MapAll(table).Single(), 7);
    }

    [Fact]
    public void AnObjectWithoutTheMembersGetsEveryKindOfDeclaredDefault()
    {
        AssertDeclared(Mapper<Defaults>.Map(new Idless { Id = 7 }), 7);
    }

    [Fact]
    public void ADictionaryWithoutTheKeysGetsEveryKindOfDeclaredDefault()
    {
        AssertDeclared(Mapper<Defaults>.Map<Dictionary<string, object?>>(new() { ["Id"] = 7 }), 7);
        AssertDeclared(Mapper<Defaults>.Map<Dictionary<string, int>>(new() { ["Id"] = 7 }), 7);
    }

    [Fact]
    public void ASourceOfOnesOwnWithoutTheValuesGetsEveryKindOfDeclaredDefault()
    {
        // Values that are not there when the method is compiled.
        AssertDeclared(Mapper<Defaults>.Map(new BagSource("Id").Item(Item(("Id", "7"))))!, 7);

        // Values that each item may not have: one compiled method serves every item, and each item decides.
        ProbingSource probing = new();
        Func<Dictionary<string, string>, Probed> map = probing.For<Probed>();

        foreach (Probed made in new[] { map(Item(("Id", "8"))), map(Item(("Id", "9")))})
        {
            Assert.Equal((3, 5L, "hello", Mood.Sad, Mood.Happy, 12.34m, default), (made.Number, made.Big, made.Text, made.Mood, made.Optional, made.Price, made.Stamp));
        }

        Probed given = map(Item(("Id", "1"), ("Number", "42"), ("Big", "6"), ("Text", "t"), ("Price", "1.5")));

        Assert.Equal((42, 6L, "t", Mood.Sad, 1.5m), (given.Number, given.Big, given.Text, given.Mood, given.Price));
    }

    [Fact]
    public void ADeclaredDefaultIsGivenInAQueryProjection()
    {
        Func<Idless, Defaults> project = Mapper<Idless, Defaults>.Projection.Compile();

        AssertDeclared(project(new Idless { Id = 9 }), 9);
    }

    [Fact]
    public void ASourceThatHasAValueUsesItNotTheDefault()
    {
        BagSource source = new("Id", "Number", "Text", "Mood", "Optional", "Tiny", "Stamp");

        Defaults made = Mapper<Defaults>.Map(source.Item(Item(
            ("Id", "1"), ("Number", "42"), ("Text", "given"), ("Mood", "Calm"), ("Optional", "Calm"), ("Tiny", "None"), ("Stamp", "2001-02-03"))))!;

        Assert.Equal(42, made.Number);
        Assert.Equal("given", made.Text);
        Assert.Equal(Mood.Calm, made.Mood);
        Assert.Equal(Mood.Calm, made.Optional);
        Assert.Equal(Small.None, made.Tiny);
        Assert.Equal(new DateTime(2001, 2, 3), made.Stamp);

        // What is not there still gets what is declared.
        Assert.Equal(5L, made.Big);
        Assert.Equal(12.34m, made.Price);

        Defaults row = Mapper<Defaults>.Map<Dictionary<string, object?>>(new() { ["Id"] = 1, ["Number"] = 42, ["Mood"] = Mood.Calm })!;

        Assert.Equal(42, row.Number);
        Assert.Equal(Mood.Calm, row.Mood);
        Assert.Equal("hello \u00e9", row.Text);
    }

    [Fact]
    public void ANullColumnIsAMissingValue()
    {
        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Columns.Add("Number", typeof(int));
        table.Columns.Add("Big", typeof(long));
        table.Columns.Add("Nothing", typeof(string));
        table.Columns.Add("Text", typeof(string));
        table.Rows.Add(1, DBNull.Value, DBNull.Value, DBNull.Value, DBNull.Value);

        foreach (Defaults made in new[] { Mapper<Defaults>.MapAll(table).Single(), Mapper<Defaults>.MapAll(table.CreateDataReader()).Single() })
        {
            Assert.Equal(3, made.Number);
            Assert.Equal(5L, made.Big);
            Assert.Null(made.Nothing);
            Assert.Equal("hello \u00e9", made.Text);
        }
    }

    [Fact]
    public void DefaultsGivenThroughAttributesAreGiven()
    {
        void Check(Attributed made)
        {
            Assert.Equal(5, made.Id);
            Assert.Equal(new DateTime(2000, 1, 1), made.When);
            Assert.Equal(12.34m, made.Amount);
            Assert.Equal(-5.5m, made.Debt);
        }

        using DataTable table = new();
        table.Columns.Add("Id", typeof(int));
        table.Rows.Add(5);

        Check(Mapper<Attributed>.MapAll(table).Single());
        Check(Mapper<Attributed>.Map<Dictionary<string, object?>>(new(StringComparer.OrdinalIgnoreCase) { ["Id"] = 5 }));
        Check(Mapper<Attributed>.Map(new BagSource("Id").Item(Item(("Id", "5"))))!);
        Check(Mapper<Attributed>.Map(new ProbingSource().Item(Item(("Id", "5"))))!);
    }

    [Fact]
    public void AParameterWithoutADeclaredDefaultGetsTheDefaultOfItsType()
    {
        // The values are found when the method is compiled, and an item does not have them.
        foreach (Plain made in new[]
        {
            Mapper<Plain>.Map(new ProbingSource().Item(Item(("Id", "3"))))!,
            Mapper<Plain>.Map<Dictionary<string, object?>>(new() { ["Id"] = 3 })!,
        })
        {
            Assert.Equal(new Plain(3, null, 0, Mood.Calm, null), made);
        }
    }
}
