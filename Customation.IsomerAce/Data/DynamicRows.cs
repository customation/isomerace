using System.Data;
using System.Data.Common;
using System.Dynamic;

namespace Customation.IsomerAce.Data;

/// <summary>
/// Rows for callers that did not name a type: every column by name, in a
/// dictionary (names ignore case) or, for <c>dynamic</c>, an <see cref="ExpandoObject"/>.
/// Null columns are present, with a null value.
/// </summary>
internal static class DynamicRows
{
    public static Func<DbDataReader, T>? ForReader<T>(Column[] columns, int start)
    {
        if (!Handles(typeof(T)))
        {
            return null;
        }

        return reader =>
        {
            IDictionary<string, object?> row = Create<T>(columns.Length);
            for (int i = 0; i < columns.Length; i++)
            {
                row[columns[i].Name] = reader.IsDBNull(start + i) ? null : reader.GetValue(start + i);
            }

            return (T)row;
        };
    }

    public static Func<IDataRecord, T>? ForRecord<T>(Column[] columns)
    {
        if (!Handles(typeof(T)))
        {
            return null;
        }

        return record =>
        {
            IDictionary<string, object?> row = Create<T>(columns.Length);
            for (int i = 0; i < columns.Length; i++)
            {
                row[columns[i].Name] = record.IsDBNull(i) ? null : record.GetValue(i);
            }

            return (T)row;
        };
    }

    public static Func<DataRow, T>? ForRow<T>(Column[] columns)
    {
        if (!Handles(typeof(T)))
        {
            return null;
        }

        return dataRow =>
        {
            IDictionary<string, object?> row = Create<T>(columns.Length);
            for (int i = 0; i < columns.Length; i++)
            {
                row[columns[i].Name] = dataRow.IsNull(i) ? null : dataRow[i];
            }

            return (T)row;
        };
    }

    private static bool Handles(Type type)
        => type == typeof(object)
            || type == typeof(ExpandoObject)
            || type == typeof(Dictionary<string, object?>)
            || type == typeof(IDictionary<string, object?>)
            || type == typeof(IReadOnlyDictionary<string, object?>);

    private static IDictionary<string, object?> Create<T>(int capacity)
        => typeof(T) == typeof(object) || typeof(T) == typeof(ExpandoObject)
            ? new ExpandoObject()
            : new Dictionary<string, object?>(capacity, StringComparer.OrdinalIgnoreCase);
}
