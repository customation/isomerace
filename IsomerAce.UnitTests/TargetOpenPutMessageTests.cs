using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>What a target says when an open put gives a delegate that is not the action it must be.</summary>
public sealed class TargetOpenPutMessageTests
{
    private sealed class Bag
    {
        public List<int> Scores { get; set; } = [];

        public Dictionary<string, int> Counts { get; set; } = [];
    }

    [Fact]
    public void TheMessageNamesAGenericTypeAsItIsWrittenInCode()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(List<int>) ? (Action)(() => { }) : null],
        });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => target.Text(new Bag()));

        Assert.Contains("as the Put for List<Int32>: ", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("List`1", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheMessageNamesADictionaryTypeWithItsTypeArguments()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(Dictionary<string, int>) ? (Action<StringBuilder>)(_ => { }) : null],
        });

        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => target.Text(new Bag()));

        Assert.Contains("for Dictionary<String, Int32>: an Action<StringBuilder, String, Dictionary<String, Int32>> is wanted.", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheArticleOfTheDelegateGivenFollowsItsName()
    {
        ProbeTarget target = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(List<int>) ? (Action)(() => { }) : null],
        });
        ProbeTarget other = new(new ProbeOptions
        {
            OpenPuts = [type => type == typeof(List<int>) ? (Func<int>)(() => 1) : null],
        });

        Assert.Contains("gave an Action as the Put", Assert.Throws<InvalidOperationException>(() => target.Text(new Bag())).Message, StringComparison.Ordinal);
        Assert.Contains("gave a Func<Int32> as the Put", Assert.Throws<InvalidOperationException>(() => other.Text(new Bag())).Message, StringComparison.Ordinal);
    }
}
