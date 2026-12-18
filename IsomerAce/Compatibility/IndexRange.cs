#if NETSTANDARD2_0
namespace System
{
    /// <summary>A position in a sequence, counted from the start or, for <c>^n</c>, from the end.</summary>
    internal readonly struct Index : IEquatable<Index>
    {
        // From the end, the value is stored as its complement, so that ^0 (the end itself) is not 0.
        private readonly int _value;

        public Index(int value, bool fromEnd = false)
        {
            if (value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value), "The value must not be negative.");
            }

            _value = fromEnd ? ~value : value;
        }

        private Index(int value) => _value = value;

        public static Index Start => new(0);

        public static Index End => new(~0);

        public int Value => _value < 0 ? ~_value : _value;

        public bool IsFromEnd => _value < 0;

        public static Index FromStart(int value) => new(value);

        public static Index FromEnd(int value) => new(value, fromEnd: true);

        public static implicit operator Index(int value) => FromStart(value);

        public int GetOffset(int length) => IsFromEnd ? length - ~_value : _value;

        public bool Equals(Index other) => _value == other._value;

        public override bool Equals(object? value) => value is Index index && _value == index._value;

        public override int GetHashCode() => _value;

        public override string ToString() => IsFromEnd ? "^" + Value : Value.ToString();
    }

    /// <summary>A stretch of a sequence, from one <see cref="Index"/> up to, not including, another.</summary>
    internal readonly struct Range : IEquatable<Range>
    {
        public Range(Index start, Index end)
        {
            Start = start;
            End = end;
        }

        public static Range All => new(Index.Start, Index.End);

        public Index Start { get; }

        public Index End { get; }

        public static Range StartAt(Index start) => new(start, Index.End);

        public static Range EndAt(Index end) => new(Index.Start, end);

        public (int Offset, int Length) GetOffsetAndLength(int length)
        {
            int start = Start.GetOffset(length);
            int end = End.GetOffset(length);

            if ((uint)end > (uint)length || (uint)start > (uint)end)
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }

            return (start, end - start);
        }

        public bool Equals(Range other) => Start.Equals(other.Start) && End.Equals(other.End);

        public override bool Equals(object? value) => value is Range range && Equals(range);

        public override int GetHashCode() => (Start.GetHashCode() * 31) + End.GetHashCode();

        public override string ToString() => Start + ".." + End;
    }
}
#endif
