using System.Text;

namespace Customation.IsomerAce.UnitTests;

/// <summary>A graph that contains itself, through whatever it passes: it fails and says so, it does not end the process.</summary>
public sealed class TargetGraphTests
{
    /// <summary>A target whose writer has no limit of its own on how deep it goes, and no put for an object.</summary>
    private sealed class Unlimited : Target<StringBuilder, string>
    {
        public Unlimited()
            : base(name => name)
        {
            Put<int>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));
            PutElement<int>((writer, value) => writer.Append(value).Append(';'));
            Item(writer => writer.Append('{'), writer => writer.Append('}'));
            Nested((writer, name) => writer.Append(name).Append(":{"), writer => writer.Append('}'));
            Collection((writer, name) => writer.Append(name).Append(":["), writer => writer.Append(']'));
            Items(writer => writer.Append('['), writer => writer.Append(']'));
        }

        public void Written<TSource>(TSource item) => Write(item, new StringBuilder());
    }

    private static void Fails(Action write)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(write);

        Assert.Contains("nested too deep", error.Message);
        Assert.Contains("cycle", error.Message);
    }

    [Fact]
    public void AListThatHoldsItselfFails()
    {
        List<object> list = [];
        list.Add(list);

        Fails(() => new Unlimited().Written(list));
    }

    [Fact]
    public void AnArrayThatHoldsItselfFails()
    {
        object[] array = new object[1];
        array[0] = array;

        Fails(() => new Unlimited().Written(array));
    }

    [Fact]
    public void ADictionaryThatHoldsItselfFails()
    {
        Dictionary<string, object> dictionary = [];
        dictionary["x"] = dictionary;

        Fails(() => new Unlimited().Written(dictionary));
    }

    [Fact]
    public void AListThatHoldsItselfInsideAnObjectFails()
    {
        List<object> list = [];
        list.Add(list);

        Fails(() => new Unlimited().Written(new { Items = list }));
    }
}
