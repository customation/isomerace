using System.Collections;
using System.Data.Common;

namespace Customation.IsomerAce.Benchmarks;

/// <summary>
/// An in-memory reader over rows of <see cref="Post"/> columns, so a benchmark
/// measures the mapper and not a database. It behaves as real providers do:
/// the typed getters return values as they are, <see cref="GetValue"/> boxes.
/// </summary>
public sealed class PostDataReader(int rowCount) : DbDataReader
{
    private static readonly string[] Names =
    [
        "Id", "Text", "CreationDate", "LastChangeDate",
        "Counter1", "Counter2", "Counter3", "Counter4", "Counter5",
        "Counter6", "Counter7", "Counter8", "Counter9",
    ];

    private static readonly DateTime Epoch = new(2011, 9, 8);
    private static readonly string[] Texts = [.. Enumerable.Range(0, 64).Select(i => new string('x', 200 + i))];

    private int _row = -1;

    public void Reset() => _row = -1;

    public override int FieldCount => Names.Length;
    public override bool HasRows => rowCount > 0;
    public override bool IsClosed => false;
    public override int Depth => 0;
    public override int RecordsAffected => -1;

    public override bool Read() => ++_row < rowCount;
    public override bool NextResult() => false;

    public override string GetName(int ordinal) => Names[ordinal];
    public override int GetOrdinal(string name) => Array.IndexOf(Names, name);
    public override string GetDataTypeName(int ordinal) => GetFieldType(ordinal).Name;

    public override Type GetFieldType(int ordinal) => ordinal switch
    {
        1 => typeof(string),
        2 or 3 => typeof(DateTime),
        _ => typeof(int),
    };

    /// <summary>Counter columns are null on every third row, offset by column.</summary>
    public override bool IsDBNull(int ordinal) => ordinal >= 4 && (_row + ordinal) % 3 == 0;

    public override int GetInt32(int ordinal) => ordinal == 0 ? _row : _row + ordinal;
    public override string GetString(int ordinal) => Texts[_row & 63];
    public override DateTime GetDateTime(int ordinal) => Epoch.AddTicks(_row * 10_000_000L + ordinal);

    public override object GetValue(int ordinal)
    {
        if (IsDBNull(ordinal))
        {
            return DBNull.Value;
        }

        return ordinal switch
        {
            1 => GetString(ordinal),
            2 or 3 => GetDateTime(ordinal),
            _ => GetInt32(ordinal),
        };
    }

    public override int GetValues(object[] values)
    {
        int count = Math.Min(values.Length, FieldCount);
        for (int i = 0; i < count; i++)
        {
            values[i] = GetValue(i);
        }

        return count;
    }

    public override object this[int ordinal] => GetValue(ordinal);
    public override object this[string name] => GetValue(GetOrdinal(name));

    public override bool GetBoolean(int ordinal) => throw new InvalidCastException();
    public override byte GetByte(int ordinal) => throw new InvalidCastException();
    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => throw new InvalidCastException();
    public override char GetChar(int ordinal) => throw new InvalidCastException();
    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => throw new InvalidCastException();
    public override decimal GetDecimal(int ordinal) => throw new InvalidCastException();
    public override double GetDouble(int ordinal) => throw new InvalidCastException();
    public override float GetFloat(int ordinal) => throw new InvalidCastException();
    public override Guid GetGuid(int ordinal) => throw new InvalidCastException();
    public override short GetInt16(int ordinal) => throw new InvalidCastException();
    public override long GetInt64(int ordinal) => throw new InvalidCastException();
    public override IEnumerator GetEnumerator() => throw new NotSupportedException();
}
