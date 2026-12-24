using System.Collections;
using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;

namespace IsomerAce.Data;

/// <summary>
/// What is MySQL's own about reading values. It has no type for a moment with
/// an offset: its providers write a <see cref="DateTimeOffset"/> as a
/// <c>datetime</c> in UTC, so a <c>datetime</c> that is read as one is in UTC,
/// where a <see cref="DateTime"/> of no kind from elsewhere is in the
/// machine's zone. The library references no provider: MySQL's are known by
/// the names of their classes.
/// </summary>
internal static class MySqlRules
{
    /// <summary>Whether each class of command met so far is a provider's own, with parameters from the same assembly.</summary>
    private static readonly ConcurrentDictionary<Type, bool> OwnCommands = new();

    /// <summary>Whether a class is one of a MySQL provider's, all of which have its name in theirs.</summary>
    public static bool Names(Type type) => (type.FullName ?? "").Contains("MySql", StringComparison.Ordinal);

    /// <summary>
    /// Whether a command is for MySQL, by the class of its parameters: a class
    /// that wraps a connection hands out the provider's own, whatever its own name is.
    /// </summary>
    public static bool Owns(DbCommand command) => Names(command.CreateParameter().GetType());

    /// <summary>Whether a connection is one to MySQL, or wraps one: see <see cref="Owns(DbCommand)"/>.</summary>
    public static bool Owns(DbConnection connection)
    {
        using DbCommand command = connection.CreateCommand();
        return Owns(command);
    }

    /// <summary>The moment that a <c>datetime</c> of MySQL stands for.</summary>
    public static DateTimeOffset Moment(DateTime utc) => new(DateTime.SpecifyKind(utc, DateTimeKind.Utc));

    /// <summary>A single value that <paramref name="command"/> gave, as a <typeparamref name="T"/> is made from it.</summary>
    public static object Value<T>(object value, DbCommand command)
        => IsMoment<T>(value) && Owns(command) ? Moment((DateTime)value) : value;

    /// <summary>The value that a command left in <paramref name="parameter"/>, as a <typeparamref name="T"/> is made from it.</summary>
    public static object Value<T>(object value, DbParameter parameter)
        => IsMoment<T>(value) && Names(parameter.GetType()) ? Moment((DateTime)value) : value;

    /// <summary>Whether a value is a clock time that is to be a moment, by the library's own conversion.</summary>
    private static bool IsMoment<T>(object value)
        => (typeof(T) == typeof(DateTimeOffset) || typeof(T) == typeof(DateTimeOffset?))
            && value is DateTime && !Conversions.HasCustom(typeof(DateTime), typeof(DateTimeOffset));

    /// <summary>
    /// The reader that <paramref name="command"/> gave, in one of a class that
    /// is known for MySQL's when its own is not: a profiler wraps the readers
    /// too, and the values read must not depend on whether it is there.
    /// </summary>
    public static DbDataReader Reader(DbDataReader reader, DbCommand command)
        => IsOwn(command) || Names(reader.GetType()) || !Owns(command) ? reader : new MySqlReader(reader);

    /// <summary>Whether a command is of a provider's own class, and its readers then are too: the answer for nearly every query, so it is kept.</summary>
    private static bool IsOwn(DbCommand command)
    {
        Type type = command.GetType();

        if (!OwnCommands.TryGetValue(type, out bool own))
        {
            own = command.CreateParameter().GetType().Assembly == type.Assembly;
            OwnCommands[type] = own;
        }

        return own;
    }
}

/// <summary>
/// A reader of MySQL's behind a class of another name. Every call is passed
/// on, and a <c>datetime</c> that is read as a <see cref="DateTimeOffset"/> is
/// in UTC, as the provider's own reader has it. <see cref="ReaderSource"/>
/// knows it by its name, as it does the provider's.
/// </summary>
internal sealed class MySqlReader(DbDataReader inner) : DbDataReader
{
    public override int FieldCount => inner.FieldCount;

    public override int VisibleFieldCount => inner.VisibleFieldCount;

    public override int Depth => inner.Depth;

    public override bool HasRows => inner.HasRows;

    public override bool IsClosed => inner.IsClosed;

    public override int RecordsAffected => inner.RecordsAffected;

    public override object this[int ordinal] => inner[ordinal];

    public override object this[string name] => inner[name];

    public override T GetFieldValue<T>(int ordinal)
        => typeof(T) == typeof(DateTimeOffset) && inner.GetFieldType(ordinal) == typeof(DateTime)
            ? (T)(object)MySqlRules.Moment(inner.GetDateTime(ordinal))
            : inner.GetFieldValue<T>(ordinal);

    public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);

    public override byte GetByte(int ordinal) => inner.GetByte(ordinal);

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
        => inner.GetBytes(ordinal, dataOffset, buffer!, bufferOffset, length);

    public override char GetChar(int ordinal) => inner.GetChar(ordinal);

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
        => inner.GetChars(ordinal, dataOffset, buffer!, bufferOffset, length);

    public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);

    public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);

    public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);

    public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);

    public override IEnumerator GetEnumerator() => inner.GetEnumerator();

    public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);

    public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);

    public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);

    public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);

    public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);

    public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);

    public override string GetName(int ordinal) => inner.GetName(ordinal);

    public override int GetOrdinal(string name) => inner.GetOrdinal(name);

    public override string GetString(int ordinal) => inner.GetString(ordinal);

    public override object GetValue(int ordinal) => inner.GetValue(ordinal);

    public override int GetValues(object[] values) => inner.GetValues(values);

    public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);

    public override DataTable GetSchemaTable() => inner.GetSchemaTable()!;

    public override bool Read() => inner.Read();

    public override Task<bool> ReadAsync(CancellationToken cancellationToken) => inner.ReadAsync(cancellationToken);

    public override bool NextResult() => inner.NextResult();

    public override Task<bool> NextResultAsync(CancellationToken cancellationToken) => inner.NextResultAsync(cancellationToken);

    public override void Close() => inner.Close();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }
    }

#if !NETSTANDARD2_0
    public override Task CloseAsync() => inner.CloseAsync();

    public override ValueTask DisposeAsync() => inner.DisposeAsync();
#endif
}
