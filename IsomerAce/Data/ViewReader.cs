using System.Data;

namespace IsomerAce.Data;

/// <summary>
/// A row of a <see cref="DataView"/> as a record: the columns of its table, with the values the view shows. What
/// a row view is for .NET are the properties of a cursor, which say nothing of the row.
/// </summary>
/// <remarks>The view's own indexer is asked, which knows the version of the row the view is of: the original one, or that of a deleted row.</remarks>
internal class ViewRecord(DataTable table, DataRowView? row) : IDataRecord
{
    /// <summary>The row the record is on.</summary>
    protected DataRowView? Row { get; set; } = row;

    public ViewRecord(DataRowView row)
        : this(row.DataView.Table!, row)
    {
    }

    public object this[int i] => Row![i];

    public object this[string name] => Row![name];

    public int FieldCount => table.Columns.Count;

    public string GetName(int i) => table.Columns[i].ColumnName;

    public Type GetFieldType(int i) => table.Columns[i].DataType;

    public string GetDataTypeName(int i) => GetFieldType(i).Name;

    public int GetOrdinal(string name) => table.Columns.IndexOf(name) is >= 0 and int index ? index : throw new IndexOutOfRangeException(name);

    public object GetValue(int i) => Row![i];

    public int GetValues(object[] values)
    {
        int count = Math.Min(values.Length, FieldCount);

        for (int i = 0; i < count; i++)
        {
            values[i] = GetValue(i);
        }

        return count;
    }

    public bool IsDBNull(int i) => Row![i] is DBNull;

    public bool GetBoolean(int i) => (bool)Row![i];

    public byte GetByte(int i) => (byte)Row![i];

    public char GetChar(int i) => (char)Row![i];

    public DateTime GetDateTime(int i) => (DateTime)Row![i];

    public decimal GetDecimal(int i) => (decimal)Row![i];

    public double GetDouble(int i) => (double)Row![i];

    public float GetFloat(int i) => (float)Row![i];

    public Guid GetGuid(int i) => (Guid)Row![i];

    public short GetInt16(int i) => (short)Row![i];

    public int GetInt32(int i) => (int)Row![i];

    public long GetInt64(int i) => (long)Row![i];

    public string GetString(int i) => (string)Row![i];

    public IDataReader GetData(int i) => throw new NotSupportedException();

    public long GetBytes(int i, long fieldOffset, byte[]? buffer, int bufferoffset, int length) => throw new NotSupportedException();

    public long GetChars(int i, long fieldoffset, char[]? buffer, int bufferoffset, int length) => throw new NotSupportedException();
}

/// <summary>The rows of a <see cref="DataView"/>, in the view's order, as a reader.</summary>
internal sealed class ViewReader(DataView view) : ViewRecord(view.Table ?? throw new InvalidOperationException("The DataView is of no table, so it has no columns."), null), IDataReader
{
    private int _next;

    public int Depth => 0;

    public bool IsClosed => false;

    public int RecordsAffected => -1;

    public bool Read()
    {
        if (_next >= view.Count)
        {
            return false;
        }

        Row = view[_next++];
        return true;
    }

    public bool NextResult() => false;

    public DataTable? GetSchemaTable() => null;

    public void Close()
    {
    }

    public void Dispose()
    {
    }
}
