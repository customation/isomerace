#if NETSTANDARD2_0
using System.Collections.ObjectModel;
using System.Data;
using System.Data.Common;

namespace Customation.IsomerAce;

/// <summary>
/// The column schema of a reader. Here only a reader that generates it itself
/// (as the database providers' readers do) can give it; a reader that does
/// not is described from its schema table, as the reader class of newer
/// runtimes does.
/// </summary>
internal static class ColumnSchema
{
    extension(DbDataReader reader)
    {
        public ReadOnlyCollection<DbColumn> GetColumnSchema()
        {
            if (reader is IDbColumnSchemaGenerator generator)
            {
                return generator.GetColumnSchema();
            }

            List<DbColumn> columns = [];
            DataTable? table = reader.GetSchemaTable();

            if (table != null)
            {
                foreach (DataRow row in table.Rows)
                {
                    columns.Add(new TableColumn(row));
                }
            }

            return new ReadOnlyCollection<DbColumn>(columns);
        }
    }

    /// <summary>A column described by one row of a schema table.</summary>
    private sealed class TableColumn : DbColumn
    {
        public TableColumn(DataRow row)
        {
            AllowDBNull = Value<bool>(row, "AllowDBNull");
            BaseCatalogName = Text<string>(row, "BaseCatalogName");
            BaseColumnName = Text<string>(row, "BaseColumnName");
            BaseSchemaName = Text<string>(row, "BaseSchemaName");
            BaseServerName = Text<string>(row, "BaseServerName");
            BaseTableName = Text<string>(row, "BaseTableName");
            ColumnName = Text<string>(row, "ColumnName") ?? "";
            ColumnOrdinal = Value<int>(row, "ColumnOrdinal");
            ColumnSize = Value<int>(row, "ColumnSize");
            IsAliased = Value<bool>(row, "IsAliased");
            IsAutoIncrement = Value<bool>(row, "IsAutoIncrement");
            IsExpression = Value<bool>(row, "IsExpression");
            IsHidden = Value<bool>(row, "IsHidden");
            IsIdentity = Value<bool>(row, "IsIdentity");
            IsKey = Value<bool>(row, "IsKey");
            IsLong = Value<bool>(row, "IsLong");
            IsReadOnly = Value<bool>(row, "IsReadOnly");
            IsUnique = Value<bool>(row, "IsUnique");
            NumericPrecision = Value<int>(row, "NumericPrecision");
            NumericScale = Value<int>(row, "NumericScale");
            UdtAssemblyQualifiedName = Text<string>(row, "UdtAssemblyQualifiedName");
            DataType = Text<Type>(row, "DataType");
            DataTypeName = Text<string>(row, "DataTypeName");
        }

        /// <summary>The cell of a column the table has and the row fills; null for any other.</summary>
        private static T? Value<T>(DataRow row, string name)
            where T : struct
            => row.Table.Columns.Contains(name) && row[name] is T value ? value : null;

        private static T? Text<T>(DataRow row, string name)
            where T : class
            => row.Table.Columns.Contains(name) ? row[name] as T : null;
    }
}
#endif
