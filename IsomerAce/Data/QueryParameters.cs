using System.Collections;
using System.Data;
using System.Data.Common;

namespace IsomerAce.Data;

/// <summary>
/// Parameters built one by one, for what an object's members cannot say: a
/// database type, a size, or a direction other than input. After the command
/// has run, <see cref="Get{T}"/> returns what it wrote to output parameters.
/// </summary>
/// <example>
/// <code>
/// QueryParameters parameters = new QueryParameters(new { customerId })
///     .Add("total", dbType: DbType.Decimal, direction: ParameterDirection.Output, precision: 18, scale: 2);
/// connection.Execute("dbo.CustomerTotal", parameters, commandType: CommandType.StoredProcedure);
/// decimal total = parameters.Get&lt;decimal&gt;("total");
/// </code>
/// </example>
public sealed class QueryParameters
{
    private sealed class Entry(string name)
    {
        public string Name => name;
        public object? Value;
        public DbType? DbType;
        public ParameterDirection Direction;
        public int? Size;
        public byte? Precision;
        public byte? Scale;

        /// <summary>The provider's parameter from the latest command, to read output from.</summary>
        public DbParameter? Bound;
    }

    private readonly List<Entry> _entries = [];
    private readonly List<object> _objects = [];

    /// <summary>Creates an empty set.</summary>
    public QueryParameters()
    {
    }

    /// <summary>Creates a set that starts with the members of <paramref name="values"/>.</summary>
    public QueryParameters(object? values)
    {
        if (values != null)
        {
            AddAll(values);
        }
    }

    /// <summary>
    /// Adds a parameter, or replaces the one of that name.
    /// </summary>
    /// <param name="name">The parameter's name, with or without its prefix.</param>
    /// <param name="value">The value; a collection is expanded for <c>in</c>.</param>
    /// <param name="dbType">The database type, when the value's own type does not say it (ANSI strings, say).</param>
    /// <param name="direction">Input, output, both, or the return value of a procedure.</param>
    /// <param name="size">The size, for strings and binary. Output strings need one.</param>
    /// <param name="precision">The total digits of a decimal.</param>
    /// <param name="scale">The digits after the decimal point.</param>
    public QueryParameters Add(string name, object? value = null, DbType? dbType = null,
        ParameterDirection direction = ParameterDirection.Input, int? size = null, byte? precision = null, byte? scale = null)
    {
        _entries.RemoveAll(entry => SameName(entry.Name, name));
        _entries.Add(new Entry(name)
        {
            Value = value, DbType = dbType, Direction = direction, Size = size, Precision = precision, Scale = scale,
        });

        return this;
    }

    /// <summary>
    /// Adds a parameter for each public property and field of <paramref name="values"/>,
    /// or each entry of a dictionary.
    /// </summary>
    public QueryParameters AddAll(object values)
    {
        _objects.Add(values);
        return this;
    }

    /// <summary>
    /// The names of the parameters it holds, in the order a command gets them:
    /// the members of each object given to <see cref="AddAll"/> or to the
    /// constructor (the keys, for a dictionary), then the parameters added
    /// with <see cref="Add"/>. Each name is as it was given, with its prefix
    /// if it had one. Output and return-value parameters are among them.
    /// </summary>
    /// <remarks>
    /// For code that writes the command text from the parameters, such as a
    /// call of a function: <c>select * from totals(@customerId, @year)</c>.
    /// The list is made when it is asked for; a parameter added later is not in it.
    /// </remarks>
    public IReadOnlyList<string> Names
    {
        get
        {
            List<string> names = [];

            foreach (object values in _objects)
            {
                names.AddRange(ParameterBinder.Names(values));
            }

            foreach (Entry entry in _entries)
            {
                names.Add(entry.Name);
            }

            return names;
        }
    }

    /// <summary>
    /// The value of a parameter added with <see cref="Add"/>, as the latest
    /// command left it: what the database wrote, for an output parameter.
    /// Null gives the default of <typeparamref name="T"/>. Output values are
    /// there once the command's rows have been read.
    /// </summary>
    public T? Get<T>(string name)
    {
        Entry entry = _entries.Find(entry => SameName(entry.Name, name))
            ?? throw new ArgumentException($"There is no parameter '{name}'.", nameof(name));

        object? value = entry.Bound != null ? entry.Bound.Value : entry.Value;

        return value is null or DBNull ? default
            : entry.Bound != null && entry.Direction != ParameterDirection.Input ? Conversions.Unbox<T>(MySqlRules.Value<T>(value, entry.Bound))
            : Conversions.Unbox<T>(value);
    }

    internal void Bind(DbCommand command)
    {
        foreach (object values in _objects)
        {
            ParameterBinder.Bind(command, values);
        }

        foreach (Entry entry in _entries)
        {
            bool plain = entry.DbType == null && entry.Size == null && entry.Precision == null && entry.Scale == null
                && entry.Direction == ParameterDirection.Input;

            if (plain && entry.Value is IEnumerable and not string and not byte[])
            {
                ParameterBinder.AddList(command, entry.Name, (IEnumerable)entry.Value);
                entry.Bound = null;
                continue;
            }

            if (plain)
            {
                ParameterBinder.AddObject(command, entry.Name, entry.Value);
                entry.Bound = command.Parameters[^1];
                continue;
            }

            DbParameter parameter = command.CreateParameter();
            parameter.ParameterName = entry.Name;
            parameter.Direction = entry.Direction;
            ParameterBinder.SetValue(parameter, ParameterBinder.ToDatabase(entry.Value) ?? DBNull.Value);

            if (entry.DbType is DbType dbType)
            {
                parameter.DbType = dbType;
            }

            if (entry.Size is int size)
            {
                parameter.Size = size;
            }

            if (entry.Precision is byte precision)
            {
                parameter.Precision = precision;
            }

            if (entry.Scale is byte scale)
            {
                parameter.Scale = scale;
            }

            command.Parameters.Add(parameter);
            entry.Bound = parameter;
        }
    }

    /// <summary>Names match ignoring case and a leading @, : or $.</summary>
    private static bool SameName(string left, string right)
        => string.Equals(left.TrimStart('@', ':', '$'), right.TrimStart('@', ':', '$'), StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A table passed as one parameter (SQL Server's table-valued parameters).
/// </summary>
/// <param name="Table">The rows.</param>
/// <param name="TypeName">
/// The database's name for the table type, such as <c>dbo.IntList</c>. Needed
/// in SQL text; a stored procedure knows its parameter's type.
/// </param>
public sealed record TableValuedParameter(DataTable Table, string? TypeName);

/// <summary>Helpers for passing tables as parameters.</summary>
public static class DataTableExtensions
{
    /// <summary>
    /// Wraps <paramref name="table"/> for use as a parameter value:
    /// <c>new { ids = table.AsTableValuedParameter("dbo.IntList") }</c>.
    /// </summary>
    public static TableValuedParameter AsTableValuedParameter(this DataTable table, string? typeName = null)
        => new(table, typeName);
}
