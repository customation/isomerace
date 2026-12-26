using System.Data;
using System.Data.Common;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;

namespace IsomerAce.Data;

/// <summary>
/// A source made of columns: a result of a query, a table. Values are found
/// by column name and have the result's order. A null column is a missing
/// value. Subclasses emit the three reads; everything else is the same for
/// all of them, so they map alike.
/// </summary>
internal abstract class ColumnsSource : MapSource
{
    private readonly Column[] _columns;
    private readonly ColumnLookup _lookup;
    private readonly SourceValue[] _values;

    protected ColumnsSource(Column[] columns)
    {
        _columns = columns;
        _lookup = new ColumnLookup(columns);
        _values = [.. columns.Select((column, index) => new ColumnValue(this, column, index))];
    }

    public override string Description => "the result's columns";

    public override SourceValue? Find(IEnumerable<string> names)
        => _lookup.Find(names) is int ordinal and >= 0 ? _values[ordinal] : null;

    public override IReadOnlyList<SourceValue> Ordered => _values;

    /// <summary>The columns, in the result's order, under their names.</summary>
    public override IReadOnlyList<(string Name, SourceValue Value)> Named
        => [.. _columns.Select((column, index) => (column.Name, _values[index]))];

    public override bool IsSingle(Type target)
        => IsOneValue(target, () => _columns.Length == 0 || ValueConversion.IsKnown(_values[0].As(target).Type, target));

    /// <summary>A single value is the first column.</summary>
    public override SourceValue Single(Type target)
        => _columns.Length == 0
            ? throw new InvalidOperationException($"A {target.Name} cannot be read: the result has no columns.")
            : _values[0];

    public override bool ReadsInOrder => true;

    public override bool Folds => true;

    public override MethodInfo FailureReporter { get; } = typeof(ColumnsSource).GetMethod(nameof(Report))!;

    /// <summary>
    /// Called from a compiled method's catch block: says which column and
    /// member failed. Database and cancellation errors pass through as they are.
    /// </summary>
    public static Exception Report(Exception exception, int step, object?[] constants)
    {
        if (exception is DbException or OperationCanceledException)
        {
            ExceptionDispatchInfo.Capture(exception).Throw();
        }

        return new DataException($"{PlanEmitter.Describe(step, constants)}: {exception.Message}", exception);
    }

    /// <summary>Pushes a bool: whether the column is null.</summary>
    protected abstract void EmitIsNull(ILGenerator il, int index);

    /// <summary>Pushes the column value as an object.</summary>
    protected abstract void EmitBoxed(ILGenerator il, int index);

    /// <summary>Pushes the column value as <paramref name="columnType"/>: the type the source reports for it, or one it <see cref="ReadsAs"/>.</summary>
    protected abstract void EmitTyped(ILGenerator il, int index, Type columnType);

    /// <summary>
    /// Whether a column that reports <paramref name="reported"/> can be read as
    /// <paramref name="wanted"/> directly: true for the fields of a text file,
    /// which are parsed as what is asked for, whatever they report.
    /// </summary>
    protected virtual bool ReadsAs(Type reported, Type wanted) => false;

    private sealed class ColumnValue(ColumnsSource source, Column column, int index) : SourceValue
    {
        public override Type Type => column.Type;

        public override SourceValue As(Type wanted)
            => wanted != column.Type && source.ReadsAs(column.Type, wanted) ? new ColumnValue(source, column with { Type = wanted }, index) : this;

        // The same column read as the same type is the same value, whichever instance says so.
        public override bool Equals(object? obj)
            => obj is ColumnValue other && ReferenceEquals(source, other.Source) && index == other.Index && column.Type == other.Type;

        public override int GetHashCode() => index;

        private ColumnsSource Source => source;

        private int Index => index;

        public override string Description => $"Column '{column.Name}' ({column.Type.Name})";

        public override int Order => index;

        /// <summary>Never null once the probe has passed.</summary>
        public override bool CanBeNull => false;

        public override bool HasProbe => true;

        public override void EmitProbe(EmitContext context, Label skip)
        {
            source.EmitIsNull(context.IL, index);
            context.IL.Emit(OpCodes.Brtrue, skip);
        }

        public override void EmitLoad(EmitContext context) => source.EmitTyped(context.IL, index, column.Type);

        public override bool HasBoxedForm => true;

        public override void EmitLoadBoxed(EmitContext context) => source.EmitBoxed(context.IL, index);
    }

    /// <summary>The typed getters that readers and records have, by the type they return.</summary>
    protected static readonly Dictionary<Type, string> Getters = new()
    {
        [typeof(bool)] = nameof(IDataRecord.GetBoolean),
        [typeof(byte)] = nameof(IDataRecord.GetByte),
        [typeof(short)] = nameof(IDataRecord.GetInt16),
        [typeof(int)] = nameof(IDataRecord.GetInt32),
        [typeof(long)] = nameof(IDataRecord.GetInt64),
        [typeof(float)] = nameof(IDataRecord.GetFloat),
        [typeof(double)] = nameof(IDataRecord.GetDouble),
        [typeof(decimal)] = nameof(IDataRecord.GetDecimal),
        [typeof(DateTime)] = nameof(IDataRecord.GetDateTime),
        [typeof(Guid)] = nameof(IDataRecord.GetGuid),
        [typeof(string)] = nameof(IDataRecord.GetString),
    };
}

/// <summary>
/// The tuned source for one <see cref="DbDataReader"/> class: its typed
/// getters, so numbers and dates never pass through an object.
/// </summary>
/// <remarks>
/// The calls are bound to the reader's own class, not to
/// <see cref="DbDataReader"/>. For a sealed reader class the JIT then calls
/// the getters directly, and can inline them, where a call through the base
/// class is a virtual dispatch every time. The compiled method casts its
/// argument to that class first, so it rejects any other reader.
/// </remarks>
/// <param name="readerType">The reader's class.</param>
/// <param name="columns">The columns to map from.</param>
/// <param name="offset">The ordinal of the first of <paramref name="columns"/> in the reader.</param>
internal sealed class ReaderSource(Type readerType, Column[] columns, int offset) : ColumnsSource(columns)
{
    private readonly MethodInfo _isDBNull = Method(readerType, nameof(DbDataReader.IsDBNull));
    private readonly MethodInfo _getValue = Method(readerType, nameof(DbDataReader.GetValue));
    private LocalBuilder _reader = null!;

    public override void EmitBegin(EmitContext context)
    {
        _reader = context.IL.DeclareLocal(readerType);
        context.IL.Emit(OpCodes.Ldarg_1);
        context.IL.Emit(OpCodes.Castclass, readerType);
        context.IL.Emit(OpCodes.Stloc, _reader);
    }

    protected override void EmitIsNull(ILGenerator il, int index) => EmitCall(il, index, _isDBNull);

    protected override void EmitBoxed(ILGenerator il, int index) => EmitCall(il, index, _getValue);

    /// <summary>
    /// The fields of a CSV file are text; its reader parses each as the type
    /// asked for. MySQL's provider reads a <c>datetime</c> as the moment it wrote
    /// when it is asked for one: see <see cref="MySqlRules"/>.
    /// </summary>
    protected override bool ReadsAs(Type reported, Type wanted)
        => readerType == typeof(CsvReader)
            ? CsvReader.Parses(wanted) && !Conversions.HasCustom(typeof(string), wanted)
            : reported == typeof(DateTime) && wanted == typeof(DateTimeOffset)
                && MySqlRules.Names(readerType)
                && !Conversions.HasCustom(reported, wanted);

    protected override void EmitTyped(ILGenerator il, int index, Type columnType)
    {
        MethodInfo getter = Getters.TryGetValue(columnType, out string? name)
            ? Method(readerType, name)
            : Method(readerType, nameof(DbDataReader.GetFieldValue)).MakeGenericMethod(columnType);

        EmitCall(il, index, getter);
    }

    private void EmitCall(ILGenerator il, int index, MethodInfo method)
    {
        il.Emit(OpCodes.Ldloc, _reader);
        il.Emit(OpCodes.Ldc_I4, offset + index);
        il.Emit(OpCodes.Callvirt, method);
    }

    /// <summary>
    /// The reader class's own override of a <see cref="DbDataReader"/> method
    /// that takes an ordinal, or the base method when the class has no single
    /// public one by that name and signature.
    /// </summary>
    private static MethodInfo Method(Type readerType, string name)
    {
        MethodInfo baseMethod = typeof(DbDataReader).GetMethod(name, [typeof(int)])!;

        try
        {
            MethodInfo? method = readerType.GetMethod(name, [typeof(int)]);
            return method != null
                && method.ReturnType.IsGenericParameter == baseMethod.ReturnType.IsGenericParameter
                && (method.ReturnType.IsGenericParameter || method.ReturnType == baseMethod.ReturnType)
                ? method
                : baseMethod;
        }
        catch (AmbiguousMatchException)
        {
            return baseMethod;
        }
    }
}

/// <summary>
/// The general source for anything that is an <see cref="IDataRecord"/>,
/// through the interface: readers and single records that are not a
/// <see cref="DbDataReader"/>, and the measure the tuned sources are held to. A type the interface has no
/// getter for is read as an object and unboxed.
/// </summary>
/// <param name="columns">The columns to map from.</param>
/// <param name="offset">The ordinal of the first of <paramref name="columns"/> in the record.</param>
internal sealed class RecordSource(Column[] columns, int offset) : ColumnsSource(columns)
{
    private static readonly MethodInfo IsDBNull = typeof(IDataRecord).GetMethod(nameof(IDataRecord.IsDBNull))!;
    private static readonly MethodInfo GetValue = typeof(IDataRecord).GetMethod(nameof(IDataRecord.GetValue))!;

    protected override void EmitIsNull(ILGenerator il, int index) => EmitCall(il, index, IsDBNull);

    protected override void EmitBoxed(ILGenerator il, int index) => EmitCall(il, index, GetValue);

    protected override void EmitTyped(ILGenerator il, int index, Type columnType)
    {
        if (Getters.TryGetValue(columnType, out string? name))
        {
            EmitCall(il, index, typeof(IDataRecord).GetMethod(name)!);
        }
        else
        {
            EmitCall(il, index, GetValue);
            il.Emit(OpCodes.Unbox_Any, columnType);
        }
    }

    private void EmitCall(ILGenerator il, int index, MethodInfo method)
    {
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldc_I4, offset + index);
        il.Emit(OpCodes.Callvirt, method);
    }
}

/// <summary>
/// Reads from a <see cref="DataRow"/>. A row only hands out objects, so a
/// typed read is the object unboxed to the column's data type.
/// </summary>
internal sealed class DataRowSource(Column[] columns) : ColumnsSource(columns)
{
    private static readonly MethodInfo IsNull = typeof(DataRow).GetMethod(nameof(DataRow.IsNull), [typeof(int)])!;
    private static readonly MethodInfo GetItem = typeof(DataRow).GetProperty("Item", [typeof(int)])!.GetMethod!;

    protected override void EmitIsNull(ILGenerator il, int index) => EmitCall(il, index, IsNull);

    protected override void EmitBoxed(ILGenerator il, int index) => EmitCall(il, index, GetItem);

    protected override void EmitTyped(ILGenerator il, int index, Type columnType)
    {
        EmitCall(il, index, GetItem);
        il.Emit(OpCodes.Unbox_Any, columnType);
    }

    private static void EmitCall(ILGenerator il, int index, MethodInfo method)
    {
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Ldc_I4, index);
        il.Emit(OpCodes.Callvirt, method);
    }
}
