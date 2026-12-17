using System.Data;
using System.Data.Common;

namespace Customation.IsomerAce.Data;

/// <summary>
/// The columns of a result, a record or a table as the engine keeps them to
/// tell shapes apart, and the comparison with what a source has now. A
/// comparison allocates nothing.
/// </summary>
internal static class ColumnShapes
{
    /// <summary>The <paramref name="length"/> columns of <paramref name="reader"/> from <paramref name="start"/> on.</summary>
    public static Column[] Of(DbDataReader reader, int start, int length)
    {
        Column[] columns = new Column[length];
        for (int i = 0; i < columns.Length; i++)
        {
            columns[i] = new Column(reader.GetName(start + i), reader.GetFieldType(start + i));
        }

        return columns;
    }

    /// <summary>The columns of <paramref name="record"/>.</summary>
    public static Column[] Of(IDataRecord record)
    {
        Column[] columns = new Column[record.FieldCount];
        for (int i = 0; i < columns.Length; i++)
        {
            columns[i] = new Column(record.GetName(i), record.GetFieldType(i));
        }

        return columns;
    }

    /// <summary>The columns of a table.</summary>
    public static Column[] Of(DataColumnCollection tableColumns)
    {
        Column[] columns = new Column[tableColumns.Count];
        for (int i = 0; i < columns.Length; i++)
        {
            columns[i] = new Column(tableColumns[i].ColumnName, tableColumns[i].DataType);
        }

        return columns;
    }

    public static bool Matches(Column[] columns, DbDataReader reader, int start)
    {
        for (int i = 0; i < columns.Length; i++)
        {
            if (reader.GetFieldType(start + i) != columns[i].Type || reader.GetName(start + i) != columns[i].Name)
            {
                return false;
            }
        }

        return true;
    }

    public static bool Matches(Column[] columns, IDataRecord record)
    {
        for (int i = 0; i < columns.Length; i++)
        {
            if (record.GetFieldType(i) != columns[i].Type || record.GetName(i) != columns[i].Name)
            {
                return false;
            }
        }

        return true;
    }

    public static bool Matches(Column[] columns, DataColumnCollection tableColumns)
    {
        if (tableColumns.Count != columns.Length)
        {
            return false;
        }

        for (int i = 0; i < columns.Length; i++)
        {
            DataColumn column = tableColumns[i];
            if (column.DataType != columns[i].Type || column.ColumnName != columns[i].Name)
            {
                return false;
            }
        }

        return true;
    }
}
