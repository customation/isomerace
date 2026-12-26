using System.Reflection;

namespace IsomerAce.UnitTests;

/// <summary>A target without nested objects, given a member whose flattened name another member has.</summary>
public sealed class TargetRepeatedNameTests
{
    public class Town
    {
        public string? City { get; set; }
    }

    public class Letter
    {
        public Town? Address { get; set; }
        public string? AddressCity { get; set; }
    }

    private class FlatTarget : Target<Dictionary<string, object?>, string>
    {
        public FlatTarget()
            : base(name => name)
        {
            Put<object>((row, name, value) => row[name] = value);
            PutNull((row, name) => row[name] = null);
        }

        public Dictionary<string, object?> Made<T>(T item)
        {
            Dictionary<string, object?> row = [];
            Mapper.Write(item, To(row));
            return row;
        }
    }

    private sealed class NamingTarget : FlatTarget
    {
        protected override string NameOf(MemberInfo member, string name)
            => member.DeclaringType == typeof(Town) ? "Town" + member.Name : name;
    }

    private sealed class ChoosingTarget : FlatTarget
    {
        protected override bool Includes(MemberInfo member) => member.Name != "AddressCity";
    }

    private static readonly Letter Item = new() { Address = new Town { City = "Oslo" }, AddressCity = "Bergen" };

    /// <summary>A target that writes by position.</summary>
    private sealed class LineTarget : Target<List<string?>, string>
    {
        public LineTarget()
            : base(name => name)
        {
            Put<string>((line, _, value) => line.Add(value));
            PutNull((line, _) => line.Add(null));
        }
    }

    [Fact]
    public void ATargetIsGivenBothValues()
    {
        List<string?> line = [];
        LineTarget target = new();
        Mapper.Write(Item, target.To(line));

        Assert.Equal(["Oslo", "Bergen"], line);
        Assert.Equal(["AddressCity", "AddressCity"], target.Names<Letter>());
    }

    [Fact]
    public void ATargetThatKeepsValuesByNameKeepsTheLast()
        => Assert.Equal(new Dictionary<string, object?> { ["AddressCity"] = "Bergen" }, new FlatTarget().Made(Item));

    [Fact]
    public void ATargetThatTellsThemApartWritesBoth()
    {
        Assert.Equal(new Dictionary<string, object?> { ["TownCity"] = "Oslo", ["AddressCity"] = "Bergen" }, new NamingTarget().Made(Item));
        Assert.Equal(new Dictionary<string, object?> { ["AddressCity"] = "Oslo" }, new ChoosingTarget().Made(Item));
    }
}
