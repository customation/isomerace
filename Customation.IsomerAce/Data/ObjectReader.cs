using System.Collections;
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;

namespace Customation.IsomerAce.Data;

/// <summary>
/// Objects as the rows of a reader: one column per public readable property
/// or field of <typeparamref name="T"/> that holds a single value, named by
/// its <see cref="SourceNameAttribute"/> or <see cref="ColumnAttribute"/>
/// when it has one, else by its own name. An array is a single value (a
/// database can have array columns). Members that hold objects or other
/// collections, indexers and <c>[NotMapped]</c> members are left out.
/// </summary>
/// <remarks>
/// <para>
/// Each member is read through a getter compiled once per
/// <typeparamref name="T"/>, so the typed getters (<see cref="GetInt32"/>,
/// <see cref="GetFieldValue{TValue}"/>) read it without boxing. A nullable
/// member is a column of its underlying type that can be null. An enum
/// member is a column of the enum type; the engine turns it into a number
/// or a name as the destination needs. A member whose type has a conversion
/// registered for parameters is a column of <see cref="object"/> holding what
/// the conversion gives; it runs once per row, however often the column is read.
/// </para>
/// </remarks>
internal sealed class ObjectReader<T> : DbDataReader
{
    /// <summary>Marks a converted value of the current row as not yet worked out.</summary>
    private static readonly object Pending = new();

    private readonly Member[] _members;
    private readonly object?[]? _converted;
    private readonly IEnumerator<T> _rows;
    private T _current = default!;
    private long _row;
    private bool _onRow;
    private bool _ended;
    private bool _closed;

    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a single value, or has no member that holds one.
    /// </exception>
    public ObjectReader(IEnumerable<T> rows)
    {
        if (TargetBinding.IsScalar(typeof(T)))
        {
            throw new NotSupportedException(
                $"A {typeof(T).Name} is a single value, and a row needs members: one per column. Pass objects with a property per column.");
        }

        _members = Plan.Members;

        if (_members.Length == 0)
        {
            throw new NotSupportedException(
                $"{typeof(T).Name} has no public property or field that holds a single value, so its objects have no columns to write.");
        }

        _converted = Plan.Converted > 0 ? new object?[Plan.Converted] : null;
        _rows = rows.GetEnumerator();
    }

    public override int FieldCount => _members.Length;

    public override int Depth => 0;

    /// <summary>Not known before the first read; true until a read finds no more rows.</summary>
    public override bool HasRows => !_ended;

    public override bool IsClosed => _closed;

    public override int RecordsAffected => -1;

    public override object this[int ordinal] => GetValue(ordinal);

    public override object this[string name] => GetValue(GetOrdinal(name));

    private T Current => _onRow ? _current : throw new InvalidOperationException("The reader is not on a row: call Read first.");

    public override bool Read()
    {
        _onRow = false;

        if (_ended || _closed || !_rows.MoveNext())
        {
            _ended = true;
            return false;
        }

        _row++;
        _current = _rows.Current;

        if (_current is null)
        {
            throw new InvalidOperationException($"Item {_row} of the rows is null. Leave nulls out of the collection.");
        }

        if (_converted != null)
        {
            Array.Fill(_converted, Pending);
        }

        _onRow = true;
        return true;
    }

    public override bool NextResult() => false;

    /// <summary>Disposes the enumerator of the rows.</summary>
    public override void Close()
    {
        if (!_closed)
        {
            _closed = true;
            _onRow = false;
            _rows.Dispose();
        }
    }

    public override string GetName(int ordinal) => _members[ordinal].Name;

    public override int GetOrdinal(string name)
    {
        for (int i = 0; i < _members.Length; i++)
        {
            if (string.Equals(_members[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        throw new IndexOutOfRangeException($"{typeof(T).Name} has no column '{name}'.");
    }

    public override Type GetFieldType(int ordinal) => _members[ordinal].Type;

    public override string GetDataTypeName(int ordinal) => _members[ordinal].Type.Name;

    public override bool IsDBNull(int ordinal)
    {
        Member member = _members[ordinal];

        return member.Slot >= 0
            ? Converted(member) is null or DBNull
            : member.IsNull is { } isNull && isNull(Current);
    }

    public override object GetValue(int ordinal)
    {
        Member member = _members[ordinal];
        return (member.Slot >= 0 ? Converted(member) : member.Boxed(Current)) ?? DBNull.Value;
    }

    /// <summary>
    /// The value of a member with a registered conversion, as the conversion
    /// gives it. The conversion runs once per row: the caller's function may
    /// be costly, and its results need not be the same twice.
    /// </summary>
    private object? Converted(Member member)
    {
        // Asked for first, so that a reader that is not on a row says so, whatever the last row left behind.
        T current = Current;
        ref object? cell = ref _converted![member.Slot];

        if (ReferenceEquals(cell, Pending))
        {
            cell = member.Boxed(current);
        }

        return cell;
    }

    public override int GetValues(object[] values)
    {
        int count = Math.Min(values.Length, _members.Length);
        for (int i = 0; i < count; i++)
        {
            values[i] = GetValue(i);
        }

        return count;
    }

    /// <summary>
    /// The member's value without boxing when <typeparamref name="TValue"/>
    /// is the column's type; as <see cref="GetValue"/> gives it (null being
    /// <see cref="DBNull.Value"/>) when it is <see cref="object"/>.
    /// </summary>
    /// <exception cref="InvalidCastException">The column holds another type.</exception>
    public override TValue GetFieldValue<TValue>(int ordinal)
    {
        Member member = _members[ordinal];

        return typeof(TValue) == typeof(object) ? (TValue)GetValue(ordinal)
            : member.Getter is Func<T, TValue> get ? get(Current)
            : throw new InvalidCastException(
                $"Column '{member.Name}' holds {member.Type.Name}, and cannot be read as {typeof(TValue).Name}.");
    }

    public override bool GetBoolean(int ordinal) => GetFieldValue<bool>(ordinal);

    public override byte GetByte(int ordinal) => GetFieldValue<byte>(ordinal);

    public override char GetChar(int ordinal) => GetFieldValue<char>(ordinal);

    public override DateTime GetDateTime(int ordinal) => GetFieldValue<DateTime>(ordinal);

    public override decimal GetDecimal(int ordinal) => GetFieldValue<decimal>(ordinal);

    public override double GetDouble(int ordinal) => GetFieldValue<double>(ordinal);

    public override float GetFloat(int ordinal) => GetFieldValue<float>(ordinal);

    public override Guid GetGuid(int ordinal) => GetFieldValue<Guid>(ordinal);

    public override short GetInt16(int ordinal) => GetFieldValue<short>(ordinal);

    public override int GetInt32(int ordinal) => GetFieldValue<int>(ordinal);

    public override long GetInt64(int ordinal) => GetFieldValue<long>(ordinal);

    public override string GetString(int ordinal) => GetFieldValue<string>(ordinal);

    public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
        => Copy(GetFieldValue<byte[]>(ordinal), dataOffset, buffer, bufferOffset, length);

    public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
        => Copy(GetFieldValue<string>(ordinal).ToCharArray(), dataOffset, buffer, bufferOffset, length);

    public override IEnumerator GetEnumerator() => new DbEnumerator(this);

    private static long Copy<TItem>(TItem[] value, long dataOffset, TItem[]? buffer, int bufferOffset, int length)
    {
        if (buffer == null)
        {
            return value.Length;
        }

        int count = (int)Math.Clamp(value.Length - dataOffset, 0, length);
        Array.Copy(value, dataOffset, buffer, bufferOffset, count);
        return count;
    }

    /// <summary>A column: a member and its compiled readers.</summary>
    /// <param name="name">The column's name.</param>
    /// <param name="type">The column's type: the member's, not nullable.</param>
    /// <param name="getter">A <c>Func&lt;T, type&gt;</c>; null for a member read only through its conversion.</param>
    /// <param name="isNull">Whether the member holds null; null for a member that never does, and for a converted member.</param>
    /// <param name="boxed">The member's value as an object, null for null.</param>
    /// <param name="slot">
    /// For a member with a registered conversion: its place among the converted
    /// values of the current row. -1 for any other member.
    /// </param>
    private sealed class Member(string name, Type type, Delegate? getter, Func<T, bool>? isNull, Func<T, object?> boxed, int slot)
    {
        public string Name => name;

        public Type Type => type;

        public Delegate? Getter => getter;

        public Func<T, bool>? IsNull => isNull;

        public Func<T, object?> Boxed => boxed;

        public int Slot => slot;
    }

    /// <summary>The columns of <typeparamref name="T"/>, worked out and compiled once.</summary>
    private static class Plan
    {
        public static readonly Member[] Members = Build();

        /// <summary>How many members have a registered conversion.</summary>
        public static int Converted { get; private set; }

        /// <summary>
        /// Public properties with a public getter and public fields, as the
        /// source side of a mapping reads them. A member that hides an
        /// inherited one of the same name replaces it: the most derived
        /// declaration wins, whether each is a property or a field.
        /// </summary>
        private static Member[] Build()
        {
            List<MemberInfo> found = [];
            List<int> depths = [];

            foreach (PropertyInfo property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetMethod?.IsPublic == true && property.GetIndexParameters().Length == 0)
                {
                    Visit(found, depths, property);
                }
            }

            foreach (FieldInfo field in typeof(T).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                Visit(found, depths, field);
            }

            List<Member> members = [];

            foreach (MemberInfo member in found)
            {
                if (!member.IsDefined(typeof(NotMappedAttribute)))
                {
                    Add(members, member, member is PropertyInfo property ? property.PropertyType : ((FieldInfo)member).FieldType);
                }
            }

            return [.. members];
        }

        /// <summary>Adds <paramref name="member"/>, or puts it in place of a member of its name that is declared higher up.</summary>
        private static void Visit(List<MemberInfo> found, List<int> depths, MemberInfo member)
        {
            int depth = 0;

            for (Type? type = member.DeclaringType?.BaseType; type != null; type = type.BaseType)
            {
                depth++;
            }

            int index = found.FindIndex(other => other.Name == member.Name);

            if (index < 0)
            {
                found.Add(member);
                depths.Add(depth);
            }
            else if (depth > depths[index])
            {
                found[index] = member;
                depths[index] = depth;
            }
        }

        private static void Add(List<Member> members, MemberInfo member, Type type)
        {
            Type core = Nullable.GetUnderlyingType(type) ?? type;
            bool converted = ParameterBinder.HasConverter(core);

            if (!converted && !TargetBinding.IsScalar(type))
            {
                return;
            }

            ParameterExpression row = Expression.Parameter(typeof(T), "row");
            Expression value = Expression.MakeMemberAccess(row, member);
            Expression boxed = Expression.Convert(value, typeof(object));
            Expression nullObject = Expression.Constant(null, typeof(object));

            if (converted)
            {
                // A type with a conversion registered for parameters goes to the database as
                // that conversion gives it, here as there. What it gives is only known per value.
                Expression database = Expression.Call(typeof(ParameterBinder).GetMethod(nameof(ParameterBinder.ToDatabase))!, boxed);

                members.Add(new Member(ColumnName(member), typeof(object), null, null,
                    Expression.Lambda<Func<T, object?>>(database, row).Compile(), Converted++));
                return;
            }

            Expression? isNull = null;

            if (core != type)
            {
                isNull = Expression.Not(Expression.Property(value, nameof(Nullable<int>.HasValue)));
                value = Expression.Call(value, type.GetMethod(nameof(Nullable<int>.GetValueOrDefault), Type.EmptyTypes)!);
            }
            else if (type == typeof(object))
            {
                isNull = Expression.OrElse(Expression.ReferenceEqual(value, nullObject), Expression.TypeIs(value, typeof(DBNull)));
            }
            else if (!type.IsValueType)
            {
                isNull = Expression.ReferenceEqual(value, nullObject);
            }

            members.Add(new Member(ColumnName(member), core,
                Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(T), core), value, row).Compile(),
                isNull == null ? null : Expression.Lambda<Func<T, bool>>(isNull, row).Compile(),
                Expression.Lambda<Func<T, object?>>(boxed, row).Compile(), -1));
        }

        /// <summary>The name a member is read under in a mapping: its first <c>[SourceName]</c>, else its <c>[Column]</c> name, else its own.</summary>
        private static string ColumnName(MemberInfo member)
            => member.GetCustomAttributes<SourceNameAttribute>(false).FirstOrDefault()?.Name
                ?? member.GetCustomAttribute<ColumnAttribute>(false)?.Name
                ?? member.Name;
    }
}
