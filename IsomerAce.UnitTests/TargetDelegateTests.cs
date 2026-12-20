using System.Text;

namespace IsomerAce.UnitTests;

/// <summary>
/// The ways a target can be given a put: a static lambda, a lambda that
/// captures, a method group of an object or of a class, a delegate with
/// several targets. All of them write the same.
/// </summary>
public sealed class TargetDelegateTests
{
    private sealed class Forms
    {
        public int I { get; set; }

        public string? S { get; set; }

        public long L { get; set; }

        public double D { get; set; }

        public bool B { get; set; }
    }

    private sealed class FormsTarget : Target<StringBuilder, string>
    {
        private readonly string _marker;

        public FormsTarget(string suffix)
            : base(static name => name)
        {
            _marker = "m";

            // A static lambda.
            Put<int>(static (writer, name, value) => writer.Append(name).Append('=').Append(value).Append(';'));

            // A lambda that captures.
            Put<string>((writer, name, value) => writer.Append(name).Append('=').Append(value).Append(suffix).Append(';'));

            // A method of the target, and a method of the class.
            Put<long>(WriteLong);
            Put<double>(WriteDouble);

            // A delegate with several targets.
            Action<StringBuilder, string, bool> first = static (writer, name, value) => writer.Append(name).Append('=').Append(value ? 'T' : 'F');
            Action<StringBuilder, string, bool> second = static (writer, name, value) => writer.Append("b;");
            Put<bool>(first + second);

            Action<StringBuilder> open = static writer => writer.Append('{');
            open += static writer => writer.Append('<');
            Action<StringBuilder> close = static writer => writer.Append('>');
            close += static writer => writer.Append('}');
            Item(open, close);

            PutNull(static (writer, name) => writer.Append(name).Append("=null;"));
        }

        private void WriteLong(StringBuilder writer, string name, long value)
            => writer.Append(name).Append('=').Append(value).Append(_marker).Append(';');

        private static void WriteDouble(StringBuilder writer, string name, double value)
            => writer.Append(name).Append('=').Append(value.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('d').Append(';');

        public string Text<T>(T item)
        {
            StringBuilder writer = new();
            Mapper.Write(item, To(writer));
            return writer.ToString();
        }
    }

    [Fact]
    public void EveryFormOfDelegateWritesItsValue()
    {
        string text = new FormsTarget("!").Text(new Forms { I = 1, S = "x", L = 2, D = 3.5, B = true });

        Assert.Equal("{<I=1;S=x!;L=2m;D=3.5d;B=Tb;>}", text);
    }

    [Fact]
    public void ADelegateIsCalledForEveryItemNotJustTheFirst()
    {
        FormsTarget target = new("?");

        Assert.Equal("{<I=1;S=a?;L=0m;D=0d;B=Fb;>}", target.Text(new Forms { I = 1, S = "a" }));
        Assert.Equal("{<I=2;S=b?;L=0m;D=0d;B=Fb;>}", target.Text(new Forms { I = 2, S = "b" }));
        Assert.Equal("{<I=3;S=null;L=0m;D=0d;B=Fb;>}", target.Text(new Forms { I = 3 }));
    }

    private sealed class Counter
    {
        public int Calls { get; private set; }

        public void Count(StringBuilder writer, string name, int value)
        {
            Calls++;
            writer.Append(value);
        }
    }

    private sealed class CountingTarget : Target<StringBuilder, string>
    {
        public CountingTarget(Counter counter)
            : base(name => name)
        {
            Put<int>(counter.Count);
        }

        public void Run<T>(T item) => Mapper.Write(item, To(new StringBuilder()));
    }

    private sealed class Pair
    {
        public int A { get; set; }

        public int B { get; set; }
    }

    [Fact]
    public void AMethodOfAnObjectIsCalledOnThatObject()
    {
        Counter counter = new();
        CountingTarget target = new(counter);

        target.Run(new Pair());
        target.Run(new Pair());

        Assert.Equal(4, counter.Calls);
    }

    private struct Tally
    {
        public int Calls;

        public void Count(StringBuilder writer, string name, int value) => Calls++;
    }

    private sealed class StructTarget : Target<StringBuilder, string>
    {
        private Tally _tally;

        public StructTarget()
            : base(name => name)
        {
            Put<int>(_tally.Count);
        }

        public int Calls => _tally.Calls;

        public void Run<T>(T item) => Mapper.Write(item, To(new StringBuilder()));
    }

    [Fact]
    public void AMethodOfAStructIsCalledThroughTheDelegateAndItsBox()
    {
        StructTarget target = new();

        target.Run(new Pair());
        target.Run(new Pair());

        // The delegate holds a copy of the struct: the target's own is not changed.
        Assert.Equal(0, target.Calls);
    }
}
