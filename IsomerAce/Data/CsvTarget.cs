using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Reflection;

namespace IsomerAce.Data;

/// <summary>
/// Writes objects, rows and dictionaries as the rows of a CSV file: what each type of value is as text, so
/// that <see cref="CsvReader"/> reads it back equal. An object inside an object is written in its place under
/// the flattened names; a collection inside an item has no field and is left out. Two serve every output,
/// one for those that write the items' names and one for those that are given the names of the columns:
/// what else differs between them is the writer's.
/// </summary>
internal sealed class CsvTarget : Target<CsvWriter, string>
{
    /// <summary>The target of the outputs that write the names of the items.</summary>
    private static readonly CsvTarget Named = new(columns: false);

    /// <summary>The target of the outputs whose caller names the columns: what the members are called does not matter.</summary>
    private static readonly CsvTarget Renamed = new(columns: true);

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly bool _columns;

    private CsvTarget(bool columns)
        : base(static name => name)
    {
        _columns = columns;

        // Text comes first: an enum is its name, and a conversion of the caller's to text is preferred to one to a number.
        Put<string>(static (writer, name, value) => writer.Text(name, value.AsSpan()));
        Put<char>(static (writer, name, value) => writer.Text(name, stackalloc char[] { value }));

        Numbers();
        DatesAndOthers();
        Put(Formatted);

        PutNull(static (writer, name) => writer.Null(name));
        PutNullElement(static writer => writer.NullRow());
        PutElement(Single);
        Item(static writer => writer.BeginRow(), static writer => writer.EndRow());
        Items(static writer => writer.BeginItems(), static writer => writer.EndItems());
    }

    /// <summary>The target of an output with <paramref name="format"/>.</summary>
    public static CsvTarget For(CsvFormat format) => format.Columns is null ? Named : Renamed;

    internal override string? RepeatedNames => _columns ? null : "Name the columns with CsvOptions.Columns, or rename one of the members.";

    /// <summary>A reader finds a column by its name in any case.</summary>
    internal override IEqualityComparer<string> SameName => StringComparer.OrdinalIgnoreCase;

    private void Numbers()
    {
        Put<byte>(static (writer, name, value) => Whole(writer, name, value));
        Put<sbyte>(static (writer, name, value) => Whole(writer, name, value));
        Put<short>(static (writer, name, value) => Whole(writer, name, value));
        Put<ushort>(static (writer, name, value) => Whole(writer, name, value));
        Put<int>(Whole);

        Put<uint>(static (writer, name, value) =>
        {
            ((long)value).TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
        });

        Put<long>(static (writer, name, value) =>
        {
            value.TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
        });

        Put<ulong>(static (writer, name, value) =>
        {
            value.TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
        });

        Put<float>(static (writer, name, value) =>
        {
            value.TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
        });

        Put<double>(static (writer, name, value) =>
        {
            value.TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
        });

        Put<decimal>(static (writer, name, value) =>
        {
            value.TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
        });
    }

    private static void Whole(CsvWriter writer, string name, int value)
    {
        value.TryFormat(writer.Open(name), out int length, default, Invariant);
        writer.Close(length);
    }

    private void DatesAndOthers()
    {
        Put<bool>(static (writer, name, value) =>
        {
            ReadOnlySpan<byte> text = value ? "true"u8 : "false"u8;
            text.CopyTo(writer.Open(name));
            writer.Close(text.Length);
        });

        Put<Guid>(static (writer, name, value) =>
        {
            value.TryFormat(writer.Open(name), out int length);
            writer.Close(length);
        });

        Put<DateTime>(static (writer, name, value) => writer.Close(IsoDate.Write(writer.Open(name), value)));
        Put<DateTimeOffset>(static (writer, name, value) => writer.Close(IsoDate.Write(writer.Open(name), value)));

        Put<TimeSpan>(static (writer, name, value) =>
        {
            value.TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
        });

#if !NETSTANDARD2_0
        Put<DateOnly>(static (writer, name, value) => writer.Close(IsoDate.WriteDate(writer.Open(name), value.Year, value.Month, value.Day)));
        Put<TimeOnly>(static (writer, name, value) => writer.Close(IsoDate.WriteTime(writer.Open(name), value.Ticks)));
#endif
    }

    /// <summary>
    /// The put for any other type that is text by its own say: one that can be formatted, and that text can be
    /// read into. A conversion to text of the caller's comes before it, and an enum is its name. A class derived
    /// from one that is its text is written as that one is: <c>IPAddress.Loopback</c> is of such a class.
    /// </summary>
    private static Delegate? Formatted(Type type)
        => Conversions.HasCustom(type, typeof(string)) || TextOf(type) is not { } written || Conversions.HasCustom(written, typeof(string))
            ? null
#if !NETSTANDARD2_0
            : written == typeof(BigInteger) ? (Action<CsvWriter, string, BigInteger>)WriteLarge
#endif

            // A method that takes the base class is one for the class too.
            : Bind(WriterOf(written), written).CreateDelegate(typeof(Action<,,>).MakeGenericType(typeof(CsvWriter), typeof(string), type));

    /// <summary>The type whose text a value of <paramref name="type"/> is: the type itself, or the nearest it derives from; null for none.</summary>
    private static Type? TextOf(Type type)
    {
        for (Type? written = type; written is not null; written = written.BaseType)
        {
            if (IsFormatted(written))
            {
                return written;
            }
        }

        return TextTypes.Base(type);
    }

    private static bool IsFormatted(Type type)
        => typeof(IFormattable).IsAssignableFrom(type) && !type.IsEnum && Conversions.Find(typeof(string), type) is not null;

    /// <summary>
    /// The method that writes a type: straight into the buffer where the type can, else through a string. An
    /// address formats itself as another text than the one it was made from, so it is never asked to.
    /// </summary>
    private static string WriterOf(Type type)
#if !NETSTANDARD2_0
        => type != typeof(Uri) && typeof(IUtf8SpanFormattable).IsAssignableFrom(type) ? nameof(WriteUtf8)
#else
        => type == typeof(Uri) ? nameof(WriteText)
#endif
            : TextTypes.Base(type) is not null ? nameof(WriteText)
            : nameof(WriteFormatted);

#if !NETSTANDARD2_0
    /// <summary>
    /// A number of any size. Its own way to format itself as UTF-8 puts it in a box for each call; as a number of
    /// 128 bits, or as characters where it is larger, it needs none.
    /// </summary>
    private static void WriteLarge(CsvWriter writer, string name, BigInteger value)
    {
        long bits = value.GetBitLength();

        if (bits <= 127)
        {
            ((Int128)value).TryFormat(writer.Open(name), out int length, default, Invariant);
            writer.Close(length);
            return;
        }

        // A digit holds more than three bits; the sign and a rounding up take one each.
        char[] digits = ArrayPool<char>.Shared.Rent(checked((int)(bits / 3) + 2));

        try
        {
            value.TryFormat(digits, out int length, default, Invariant);
            writer.Text(name, digits.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<char>.Shared.Return(digits);
        }
    }

    private static void WriteUtf8<T>(CsvWriter writer, string name, T value) where T : IUtf8SpanFormattable, IFormattable
        => writer.Formatted(name, value);
#endif

    private static void WriteText<T>(CsvWriter writer, string name, T value) => writer.Text(name, TextTypes.Text(value).AsSpan());

    private static void WriteFormatted<T>(CsvWriter writer, string name, T value) where T : IFormattable
        => writer.Text(name, value.ToString(Conversions.TextFormat<T>.Value, Invariant).AsSpan());

    /// <summary>The put for an item that is a single value: a row of one field, written as the value of a member is.</summary>
    private Delegate? Single(Type type)
        => IsSingle(type)
            ? ((ISingle)Activator.CreateInstance(typeof(SingleValue<>).MakeGenericType(type), this)!).Put
            : null;

    private interface ISingle
    {
        /// <summary>The put, as an <c>Action&lt;CsvWriter, T&gt;</c>.</summary>
        Delegate Put { get; }
    }

    private sealed class SingleValue<T>(CsvTarget target) : ISingle
    {
        /// <summary>The method for a member of the type; null until the first value.</summary>
        private Action<T, CsvWriter, string, int>? _write;

        public Delegate Put => (Action<CsvWriter, T>)Write;

        private void Write(CsvWriter writer, T value)
        {
            // An array of bytes is left out as a member too, unless the caller says what its text is.
            if (typeof(T) == typeof(byte[]) && target.Writes.Converted(typeof(T), named: true) is null)
            {
                writer.NoText(typeof(T));
            }

            string name = writer.BeginSingle(typeof(T));
            (_write ??= target.ForNamed<T>())(value, writer, name, 0);
            writer.EndRow();
        }
    }

    /// <summary>Whether a type is one value in a field: what the engine takes for one, and what this target has a put for beyond that.</summary>
    private static bool IsSingle(Type type)
        => type.IsArray
            ? type == typeof(byte[])
            : type != typeof(object) && (TargetBinding.IsScalar(type) || TextOf(type) is not null);

    private static MethodInfo Bind(string method, Type type)
        => typeof(CsvTarget).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(type);
}
