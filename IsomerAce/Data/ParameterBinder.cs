using System.Collections;
using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.RegularExpressions;

namespace IsomerAce.Data;

/// <summary>
/// Turns a parameter object into the parameters of a command: one per public
/// property or field, named after it.
/// </summary>
/// <remarks>
/// For each parameter class a method is compiled once that reads each member
/// and passes it, typed, to one of the Add methods here:
/// <code>
/// Add&lt;int&gt;(command, "Id", ((TParam)param).Id);
/// AddString(command, "Name", ((TParam)param).Name);
/// </code>
/// A dictionary of names to values is taken as it is.
/// </remarks>
internal static class ParameterBinder
{
    /// <summary>
    /// The size given to string parameters up to that length, so that a
    /// database which plans per parameter size (SQL Server) sees one size.
    /// </summary>
    private const int DefaultStringSize = 4000;

    private static readonly ConcurrentDictionary<Type, Action<DbCommand, object>> Binders = new();
    private static readonly ConcurrentDictionary<Type, string[]> MemberNames = new();

    /// <summary>
    /// What a null of each type is declared as. TimeSpan is left out: it is a
    /// time of day to SQL Server and an interval to PostgreSQL.
    /// </summary>
    private static readonly Dictionary<Type, DbType> DbTypes = new()
    {
        [typeof(byte)] = DbType.Byte, [typeof(sbyte)] = DbType.SByte,
        [typeof(short)] = DbType.Int16, [typeof(ushort)] = DbType.UInt16,
        [typeof(int)] = DbType.Int32, [typeof(uint)] = DbType.UInt32,
        [typeof(long)] = DbType.Int64, [typeof(ulong)] = DbType.UInt64,
        [typeof(float)] = DbType.Single, [typeof(double)] = DbType.Double, [typeof(decimal)] = DbType.Decimal,
        [typeof(bool)] = DbType.Boolean, [typeof(string)] = DbType.String, [typeof(char)] = DbType.StringFixedLength,
        [typeof(Guid)] = DbType.Guid, [typeof(DateTime)] = DbType.DateTime, [typeof(DateTimeOffset)] = DbType.DateTimeOffset,
        [typeof(byte[])] = DbType.Binary,
#if !NETSTANDARD2_0
        [typeof(DateOnly)] = DbType.Date, [typeof(TimeOnly)] = DbType.Time,
#endif
    };

    /// <summary>The database type of a value of <paramref name="type"/> for a parameter that has to say it; null for a type it is not known for.</summary>
    public static DbType? TypeOf(Type type)
        => type == typeof(TimeSpan) ? DbType.Time : DbTypes.TryGetValue(type, out DbType dbType) ? dbType : null;

    /// <summary>Per value type, a caller's conversion to what the database is given.</summary>
    private static readonly ConcurrentDictionary<Type, Func<object, object?>> Converters = new();
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> TypeNameProperties = new();
    private static readonly ConcurrentDictionary<(Type Parameter, Type Value), DbType> ParameterTypes = new();
    private static volatile bool _hasConverters;
    private static volatile bool _hasParameterTypes;

    /// <summary>
    /// Registers the database type that parameters of class <typeparamref name="TParameter"/>
    /// holding a <typeparamref name="T"/> are given. <see cref="DbParameter"/> itself stands for every provider.
    /// </summary>
    public static void UseType<TParameter, T>(DbType dbType) where TParameter : DbParameter
    {
        ParameterTypes[(typeof(TParameter), typeof(T))] = dbType;
        _hasParameterTypes = true;
    }

    /// <summary>Gives a parameter its value (not null), and the database type registered for such values, if any.</summary>
    public static void SetValue(DbParameter parameter, object value)
    {
        parameter.Value = value;

        if (_hasParameterTypes
            && (ParameterTypes.TryGetValue((parameter.GetType(), value.GetType()), out DbType dbType)
                || ParameterTypes.TryGetValue((typeof(DbParameter), value.GetType()), out dbType)))
        {
            parameter.DbType = dbType;
        }
    }

    /// <summary>Registers how values of <typeparamref name="T"/> are passed to the database.</summary>
    public static void AddConverter<T, TDatabase>(Func<T, TDatabase> convert)
    {
        Converters[typeof(T)] = value => convert((T)value);
        _hasConverters = true;
    }

    /// <summary>Whether values of <paramref name="type"/> have a registered conversion.</summary>
    public static bool HasConverter(Type type) => _hasConverters && Converters.ContainsKey(type);

    /// <summary>A value as the database is to get it: through a registered conversion, an enum as its number.</summary>
    public static object? ToDatabase(object? value)
    {
        if (value != null && _hasConverters && Converters.TryGetValue(value.GetType(), out Func<object, object?>? convert))
        {
            value = convert(value);
        }

        return value is Enum ? Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType())) : value;
    }

    public static void Bind(DbCommand command, object param)
    {
        if (param is QueryParameters parameters)
        {
            parameters.Bind(command);
            return;
        }

        if (param is IEnumerable<KeyValuePair<string, object?>> named)
        {
            foreach ((string name, object? value) in named)
            {
                AddObject(command, name, value);
            }

            return;
        }

        Binders.GetOrAdd(param.GetType(), Compile)(command, param);
    }

    /// <summary>
    /// The names <see cref="Bind"/> gives a command for <paramref name="param"/>, in its order:
    /// one per member or key, also for a collection that is expanded when it is bound.
    /// </summary>
    public static IReadOnlyList<string> Names(object param)
    {
        if (param is QueryParameters parameters)
        {
            return parameters.Names;
        }

        if (param is IEnumerable<KeyValuePair<string, object?>> named)
        {
            return [.. named.Select(pair => pair.Key)];
        }

        return MemberNames.GetOrAdd(param.GetType(),
            static type => [.. Members(type).Select(member => member.Name)]);
    }

    /// <summary>The members of a parameter class that become parameters: public properties that can be read, and public fields.</summary>
    private static IEnumerable<MemberInfo> Members(Type type)
        => type.GetMembers(BindingFlags.Public | BindingFlags.Instance).Where(member
            => member is FieldInfo
                || (member is PropertyInfo { GetMethod.IsPublic: true } property && property.GetIndexParameters().Length == 0));

    private static Action<DbCommand, object> Compile(Type type)
    {
        // skipVisibility: anonymous types are internal to the caller's assembly.
        DynamicMethod method = new("Bind" + type.Name, typeof(void), [typeof(DbCommand), typeof(object)],
            typeof(ParameterBinder).Module, skipVisibility: true);

        ILGenerator il = method.GetILGenerator();
        LocalBuilder typed = il.DeclareLocal(type);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Unbox_Any, type);
        il.Emit(OpCodes.Stloc, typed);

        foreach (MemberInfo member in Members(type))
        {
            Type memberType;

            if (member is PropertyInfo property)
            {
                memberType = property.PropertyType;
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldstr, member.Name);
                il.Emit(type.IsValueType ? OpCodes.Ldloca : OpCodes.Ldloc, typed);
                il.Emit(type.IsValueType ? OpCodes.Call : OpCodes.Callvirt, property.GetMethod!);
            }
            else
            {
                FieldInfo field = (FieldInfo)member;
                memberType = field.FieldType;
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldstr, member.Name);
                il.Emit(OpCodes.Ldloc, typed);
                il.Emit(OpCodes.Ldfld, field);
            }

            MethodInfo add = AddMethod(memberType);
            if (memberType.IsValueType && !add.GetParameters()[2].ParameterType.IsValueType)
            {
                il.Emit(OpCodes.Box, memberType);
            }

            il.Emit(OpCodes.Call, add);
        }

        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<Action<DbCommand, object>>();
    }

    /// <summary>The Add method for a member of <paramref name="type"/>; all take (command, name, value).</summary>
    private static MethodInfo AddMethod(Type type)
    {
        if (type == typeof(string))
        {
            return Method(nameof(AddString));
        }

        if (typeof(DbParameter).IsAssignableFrom(type))
        {
            return Method(nameof(AddParameter));
        }

        if (type == typeof(TableValuedParameter) || Converters.ContainsKey(Nullable.GetUnderlyingType(type) ?? type))
        {
            return Method(nameof(AddObject));
        }

        if ((Nullable.GetUnderlyingType(type) ?? type) is { IsEnum: true } enumType)
        {
            return Method(type == enumType ? nameof(AddEnum) : nameof(AddNullableEnum)).MakeGenericMethod(enumType);
        }

        if (type != typeof(byte[]) && typeof(IEnumerable).IsAssignableFrom(type))
        {
            return Method(nameof(AddList));
        }

        return Method(nameof(Add)).MakeGenericMethod(type);
    }

    public static void Add<T>(DbCommand command, string name, T value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;

        if ((object?)value is { } boxed)
        {
            SetValue(parameter, _hasConverters ? ToDatabase(boxed) ?? DBNull.Value : boxed);
        }
        else
        {
            // Null: say what it is a null of, where known. Some databases need that (a null blob, say).
            parameter.Value = DBNull.Value;
            if (DbTypes.TryGetValue(Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), out DbType dbType))
            {
                parameter.DbType = dbType;
            }
        }

        command.Parameters.Add(parameter);
    }

    public static void AddString(DbCommand command, string name, string? value)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;

        if (value == null)
        {
            parameter.Value = DBNull.Value;
            parameter.DbType = DbType.String;
        }
        else
        {
            parameter.Value = value;
            if (value.Length <= DefaultStringSize)
            {
                parameter.Size = DefaultStringSize;
            }
        }

        command.Parameters.Add(parameter);
    }

    /// <summary>An enum goes in as its number.</summary>
    public static void AddEnum<TEnum>(DbCommand command, string name, TEnum value) where TEnum : struct, Enum
        => AddObject(command, name, value);

    /// <summary>A null enum goes in as a null of the enum's number type.</summary>
    public static void AddNullableEnum<TEnum>(DbCommand command, string name, TEnum? value) where TEnum : struct, Enum
    {
        if (value is TEnum present)
        {
            AddObject(command, name, present);
            return;
        }

        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = DBNull.Value;
        parameter.DbType = DbTypes[Enum.GetUnderlyingType(typeof(TEnum))];
        command.Parameters.Add(parameter);
    }

    /// <summary>A parameter the caller built: added as it is, under its own name.</summary>
    public static void AddParameter(DbCommand command, string name, DbParameter? parameter)
    {
        if (parameter != null)
        {
            command.Parameters.Add(parameter);
        }
    }

    /// <summary>
    /// A collection becomes one parameter per element, and its name in the
    /// command text becomes the list: <c>in @ids</c> turns into
    /// <c>in (@ids1,@ids2)</c>. An empty collection becomes a subquery with no
    /// rows. PostgreSQL takes arrays as they are, so there the collection is one parameter.
    /// </summary>
    public static void AddList(DbCommand command, string name, IEnumerable? values)
    {
        if (values == null || command.Connection?.GetType().Name == "NpgsqlConnection")
        {
            AddObject(command, name, values);
            return;
        }

        // The name may come with its prefix; the text is searched for any prefix.
        name = name.TrimStart('@', ':', '$', '?');

        int count = 0;
        foreach (object? value in values)
        {
            AddObject(command, name + ++count, value);
        }

        command.CommandText = Regex.Replace(
            command.CommandText,
            $@"([?@:$]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}_])",
            match =>
            {
                if (count == 0)
                {
                    return "(SELECT NULL WHERE 1 = 0)";
                }

                StringBuilder list = new("(");
                for (int i = 1; i <= count; i++)
                {
                    list.Append(i > 1 ? "," : "").Append(match.Groups[1].Value).Append(name).Append(i);
                }

                return list.Append(')').ToString();
            },
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Adds a value whose type is known only at run time.</summary>
    public static void AddObject(DbCommand command, string name, object? value)
    {
        value = ToDatabase(value);

        switch (value)
        {
            case string text:
                AddString(command, name, text);
                return;
            case DbParameter parameter:
                command.Parameters.Add(parameter);
                return;
            case TableValuedParameter table:
                AddTable(command, name, table);
                return;
        }

        DbParameter added = command.CreateParameter();
        added.ParameterName = name;
        SetValue(added, value ?? DBNull.Value);
        command.Parameters.Add(added);
    }

    /// <summary>
    /// A table as one parameter. The type name goes into the provider's own
    /// <c>TypeName</c> property, which <see cref="DbParameter"/> does not have.
    /// </summary>
    private static void AddTable(DbCommand command, string name, TableValuedParameter table)
    {
        DbParameter parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = table.Table;

        if (table.TypeName != null)
        {
            PropertyInfo typeName = TypeNameProperties.GetOrAdd(parameter.GetType(), type => type.GetProperty("TypeName"))
                ?? throw new NotSupportedException(
                    $"{parameter.GetType().Name} has no TypeName property, so this provider cannot take a table type name.");

            typeName.SetValue(parameter, table.TypeName);
        }

        command.Parameters.Add(parameter);
    }

    private static MethodInfo Method(string name) => typeof(ParameterBinder).GetMethod(name)!;
}
