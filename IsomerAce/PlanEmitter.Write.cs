using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>
/// Writes a <see cref="WritePlan"/> down as IL: the method that writes an item
/// to a target's writer, for any source.
/// </summary>
/// <remarks>
/// The method is <c>void Write(object[] constants, TItem item, TWriter writer, int depth)</c>,
/// or with a name before the depth where the item is written under one,
/// bound to its constants so callers see an <c>Action&lt;TItem, TWriter, int&gt;</c>.
/// The depth is how many objects, collections and dictionaries the item is
/// inside: 0 for the outermost. For an object it reads, in C# terms:
/// <code>
/// if (item == null) { putNullElement(writer); return; }
/// if ((depth &amp; 15) == 0 || depth >= 1000) WriteGuard.Check(depth, 1000);
/// itemBegin(writer);
/// if (value 0 of the source is there) put0(writer, name0, (value 0, converted)); else putNull(writer, name0);
/// customerBegin(writer, nameCustomer);                      // an object under a name, written by its own method
/// customerMethod(customer, writer, nameCustomer, depth + 1);
/// itemEnd(writer);
/// </code>
/// An object, a collection and a dictionary are each a level: their methods
/// make the check and hand on the depth plus one. The method for a single
/// value is no level: it makes no check and hands on the depth it was given.
/// The 1000 is the limit of the target the method is compiled for, a constant
/// of the method.
/// What "value n of the source" is, and how to tell that it is missing, is the
/// source's business, as when a mapper is made; so is how a failing read is reported.
/// </remarks>
internal static partial class PlanEmitter
{
    /// <summary>The method that writes what <paramref name="plan"/> says.</summary>
    /// <param name="plan">What is written.</param>
    /// <param name="writerType">The target's writer.</param>
    /// <param name="nameType">What the target takes a name as.</param>
    /// <param name="table">The target's compiled methods, which the method calls for classes only known when they are met.</param>
    /// <param name="maxDepth">The target's limit: how many objects, collections and dictionaries may be inside one another.</param>
    public static Delegate Write(WritePlan plan, Type writerType, Type nameType, object table, int maxDepth)
    {
        Type[] parameters = plan.Named
            ? [typeof(object?[]), plan.Type, writerType, nameType, typeof(int)]
            : [typeof(object?[]), plan.Type, writerType, typeof(int)];

        // skipVisibility: neither the types nor the delegates the target gave need be visible from here.
        DynamicMethod method = new($"Write{plan.Type.Name}", typeof(void), parameters, typeof(PlanEmitter).Module, skipVisibility: true);

        Emitter emitter = new(method.GetILGenerator(), plan.Source, plan.Type, writerType, MapOptions.None);
        emitter.EmitWrite(plan, writerType, nameType, table, maxDepth);

        Type delegateType = plan.Named
            ? typeof(Action<,,,>).MakeGenericType(plan.Type, writerType, nameType, typeof(int))
            : typeof(Action<,,>).MakeGenericType(plan.Type, writerType, typeof(int));

        return method.CreateDelegate(delegateType, emitter.Constants());
    }

    private sealed partial class Emitter
    {
        private WritePlan _plan = null!;
        private Type _writerType = null!;
        private Type _nameType = null!;
        private object _table = null!;
        private int _maxDepth;

        public void EmitWrite(WritePlan plan, Type writerType, Type nameType, object table, int maxDepth)
        {
            _plan = plan;
            _writerType = writerType;
            _nameType = nameType;
            _table = table;
            _maxDepth = maxDepth;

            // A single value finds out that it is null when it is read; the rest are null as a whole. An item of a
            // source that says which items are null (IsNull) is asked, also where the item is a struct.
            if ((!_sourceType.IsValueType || _source.TestsNull) && plan is not ValueWrite)
            {
                EmitNullItem(plan);
            }

            if (plan is not ValueWrite)
            {
                EmitGuard(plan);
            }

            BeginBody();
            EmitAround(plan.Begin, plan.Named);

            switch (plan)
            {
                case ObjectWrite obj:
                    foreach (WriteValue value in obj.Values)
                    {
                        EmitWriteValue(value);
                    }

                    break;

                case ValueWrite single:
                    EmitWriteValue(single.Value);
                    break;

                case CollectionWrite collection:
                    EmitElements(collection);
                    break;

                case DictionaryWrite dictionary:
                    EmitEntries(dictionary);
                    break;
            }

            EmitAround(plan.End, withName: false);
            EndBody();
            _il.Emit(OpCodes.Ret);
        }

        /// <summary>
        /// if ((depth &amp; 15) == 0 || depth >= limit) WriteGuard.Check(depth, limit): what a method that is a level
        /// begins with. The limit is the target's, written into the method as a constant. It is tested at every level
        /// and the stack at the outermost and at every 16th, so that at any other level the method calls nothing for
        /// it. An object of many values, whose method has a frame to match, has the stack looked at on every level.
        /// </summary>
        private void EmitGuard(WritePlan plan)
        {
            MethodInfo check = typeof(WriteGuard).GetMethod(nameof(WriteGuard.Check))!;

            if (plan is ObjectWrite wide && Count(wide.Values) > WriteGuard.WideObject)
            {
                EmitDepth();
                _il.Emit(OpCodes.Ldc_I4, _maxDepth);
                _il.Emit(OpCodes.Call, check);
                return;
            }

            Label look = _il.DefineLabel();
            Label enter = _il.DefineLabel();

            EmitDepth();
            _il.Emit(OpCodes.Ldc_I4, WriteGuard.StackMask);
            _il.Emit(OpCodes.And);
            _il.Emit(OpCodes.Brfalse, look);
            EmitDepth();
            _il.Emit(OpCodes.Ldc_I4, _maxDepth);
            _il.Emit(OpCodes.Blt, enter);
            _il.MarkLabel(look);
            EmitDepth();
            _il.Emit(OpCodes.Ldc_I4, _maxDepth);
            _il.Emit(OpCodes.Call, check);
            _il.MarkLabel(enter);
        }

        /// <summary>How many values are read into a local of the method: those of an object written in the place of a member are its own.</summary>
        private static int Count(WriteValue[] values)
            => values.Sum(value => value.How switch
            {
                FlatHow flat => Count(flat.Values),
                LeftOutHow => 0,
                _ => 1,
            });

        /// <summary>Pushes the depth the method was given: its last argument, after the name where it has one.</summary>
        private void EmitDepth() => _il.Emit(OpCodes.Ldarg_S, (byte)(_plan.Named ? 4 : 3));

        /// <summary>
        /// Pushes the depth of what the method calls: one more than its own where the method is a level,
        /// its own where it writes a single value.
        /// </summary>
        private void EmitDepthInside()
        {
            EmitDepth();

            if (_plan is not ValueWrite)
            {
                _il.Emit(OpCodes.Ldc_I4_1);
                _il.Emit(OpCodes.Add);
            }
        }

        /// <summary>
        /// if (item == null || source.IsNull(item)) { putNullElement(writer); return; }, or putNull(writer, name) under a name.
        /// The source's own test is made only where it overrides <c>IsNull</c>, after the test for a null reference.
        /// </summary>
        private void EmitNullItem(WritePlan plan)
        {
            Label present = _il.DefineLabel();
            Label none = _il.DefineLabel();

            if (!_sourceType.IsValueType)
            {
                _il.Emit(OpCodes.Ldarg_1);
                _il.Emit(_source.TestsNull ? OpCodes.Brfalse : OpCodes.Brtrue, _source.TestsNull ? none : present);
            }

            if (_source.TestsNull)
            {
                _source.EmitIsNull(_context);
                _il.Emit(OpCodes.Brfalse, present);
            }

            _il.MarkLabel(none);

            if ((plan.Named ? plan.NullValue : plan.NullItem) is { } put)
            {
                DelegateCall.Emit(_context, put, () =>
                {
                    _il.Emit(OpCodes.Ldarg_2);

                    if (plan.Named)
                    {
                        _il.Emit(OpCodes.Ldarg_3);
                    }
                });
            }

            _il.Emit(OpCodes.Ret);
            _il.MarkLabel(present);
        }

        /// <summary>begin(writer) or begin(writer, name), or end(writer): what is around the values.</summary>
        private void EmitAround(Delegate? around, bool withName)
        {
            if (around == null)
            {
                return;
            }

            DelegateCall.Emit(_context, around, () =>
            {
                _il.Emit(OpCodes.Ldarg_2);

                if (withName)
                {
                    _il.Emit(OpCodes.Ldarg_3);
                }
            });
        }

        /// <summary>Whether a value is written under a name: its own, or the one its method is given.</summary>
        private bool IsNamed(WriteValue value) => value.Name != null || (_plan is ValueWrite && _plan.Named);

        /// <summary>Pushes the name of a value: the name function's result, or the method's last argument.</summary>
        private void EmitName(WriteValue value)
        {
            if (value.Name == null)
            {
                _il.Emit(OpCodes.Ldarg_3);
            }
            else if (_nameType.IsValueType)
            {
                // A struct held by itself would be boxed, and taking it out of the box is a call each time.
                ((ValueArgument)Activator.CreateInstance(typeof(ValueArgument<>).MakeGenericType(_nameType), value.Name)!).Emit(_context);
            }
            else
            {
                _context.EmitConstant(value.Name, _nameType);
            }
        }

        /// <summary>
        /// One value: read, converted and put; or the null put when there is
        /// none; or written by the method for its type; or, for an object
        /// written in the place of its member, its values.
        /// </summary>
        private void EmitWriteValue(WriteValue value)
        {
            switch (value.How)
            {
                case LeftOutHow:
                    return;

                case FlatHow flat:
                    foreach (WriteValue inner in flat.Values)
                    {
                        EmitWriteValue(inner);
                    }

                    return;
            }

            bool named = IsNamed(value);
            Label missing = _il.DefineLabel();

            EmitNote(named && value.Name != null
                ? $"{value.Value.Description} could not be written as '{value.Text}'"
                : $"{value.Value.Description} could not be written");

            switch (value.How)
            {
                case PutHow put:
                {
                    LocalBuilder local = EmitRead(put.Read, missing);

                    DelegateCall.Emit(_context, put.Put.Function, () =>
                    {
                        _il.Emit(OpCodes.Ldarg_2);

                        if (named)
                        {
                            EmitName(value);
                        }

                        _il.Emit(OpCodes.Ldloc, local);
                    });

                    break;
                }

                case RuntimeHow runtime:
                {
                    LocalBuilder local = EmitRead(runtime.Read, missing);

                    _context.EmitConstant(_table, _table.GetType());
                    _il.Emit(OpCodes.Ldloc, local);
                    _il.Emit(OpCodes.Ldarg_2);

                    if (named)
                    {
                        EmitName(value);
                    }

                    EmitDepthInside();
                    _il.Emit(OpCodes.Callvirt, _table.GetType().GetMethod(!named ? "WriteElement" : _plan is ObjectWrite ? "WriteMember" : "WriteNamed")!);
                    break;
                }

                case CallHow call:
                {
                    LocalBuilder local = EmitRead(call.Read, missing);

                    _context.EmitConstant(call.Method, call.Method.GetType());
                    _il.Emit(OpCodes.Ldfld, call.Method.MethodField);
                    _il.Emit(OpCodes.Ldloc, local);
                    _il.Emit(OpCodes.Ldarg_2);

                    if (named)
                    {
                        EmitName(value);
                    }

                    EmitDepthInside();
                    _il.Emit(OpCodes.Callvirt, call.Method.Invoke);
                    break;
                }
            }

            // A member of an object that is null is the member's null put; any other named value, a dictionary entry, is the plan's own.
            Delegate? nullPut = _plan is ObjectWrite objectWrite ? objectWrite.NullMember : _plan.NullValue;

            if (nullPut == null)
            {
                _il.MarkLabel(missing);
                return;
            }

            // Missing: nothing was read, and the null put says so.
            Label done = _il.DefineLabel();
            _il.Emit(OpCodes.Br, done);
            _il.MarkLabel(missing);

            DelegateCall.Emit(_context, nullPut, () =>
            {
                _il.Emit(OpCodes.Ldarg_2);

                if (named)
                {
                    EmitName(value);
                }
            });

            _il.MarkLabel(done);
        }

        /// <summary>
        /// local = the value, converted; or a branch to <paramref name="missing"/>
        /// when there is none or it is null.
        /// </summary>
        private LocalBuilder EmitRead(ReadPlan read, Label missing)
        {
            LocalBuilder local = _il.DeclareLocal(read.To);

            read.Value.EmitProbe(_context, missing);
            EmitValue(read, missing);
            _il.Emit(OpCodes.Stloc, local);

            if (!read.To.IsValueType)
            {
                _il.Emit(OpCodes.Ldloc, local);
                _il.Emit(OpCodes.Brfalse, missing);
            }

            return local;
        }

        /// <summary>beginElements(writer); every element through the method for its type, one level further in; endElements(writer).</summary>
        private void EmitElements(CollectionWrite collection)
        {
            Type element = collection.Element;
            Type type = collection.Type;
            string helper = type.IsArray ? nameof(WriteHelpers<int, int>.ArrayElements)
                : type == typeof(List<>).MakeGenericType(element) ? nameof(WriteHelpers<int, int>.ListElements)
                : nameof(WriteHelpers<int, int>.Elements);

            _il.Emit(OpCodes.Ldarg_1);

            if (type.IsValueType)
            {
                _il.Emit(OpCodes.Box, type);
            }

            _il.Emit(OpCodes.Ldarg_2);
            EmitMethodOf(collection.ElementMethod);
            EmitDepthInside();

            // A sequence that does not say what it holds has its elements as objects.
            _il.Emit(
                OpCodes.Call,
                CollectionMaps.ElementType(type) == null
                    ? typeof(WriteHelpers<,>).MakeGenericType(_writerType, _nameType).GetMethod(nameof(WriteHelpers<int, int>.ObjectElements))!
                    : Helper(helper, element));
        }

        /// <summary>Every entry of a dictionary: the key is the name, the value is written by the method for its type, one level further in.</summary>
        private void EmitEntries(DictionaryWrite dictionary)
        {
            string helper = dictionary.Type == typeof(Dictionary<,>).MakeGenericType(typeof(string), dictionary.Value)
                ? nameof(WriteHelpers<int, int>.DictionaryEntries)
                : nameof(WriteHelpers<int, int>.Entries);

            _il.Emit(OpCodes.Ldarg_1);

            if (dictionary.Type.IsValueType)
            {
                _il.Emit(OpCodes.Box, dictionary.Type);
            }

            _il.Emit(OpCodes.Ldarg_2);
            EmitMethodOf(dictionary.ValueMethod);
            _context.EmitConstant(_table, _table.GetType());
            EmitDepthInside();
            _il.Emit(
                OpCodes.Call,
                dictionary.Key == typeof(string)
                    ? Helper(helper, dictionary.Value)
                    : typeof(WriteHelpers<,>).MakeGenericType(_writerType, _nameType).GetMethod(
                        dictionary.IsConverted ? nameof(WriteHelpers<int, int>.ConvertedKeyEntries) : nameof(WriteHelpers<int, int>.TextKeyEntries))!
                        .MakeGenericMethod(dictionary.Key, dictionary.Value));
        }

        /// <summary>Pushes the method a holder has, as the delegate it is.</summary>
        private void EmitMethodOf(WriterMethod method)
        {
            _context.EmitConstant(method, method.GetType());
            _il.Emit(OpCodes.Ldfld, method.MethodField);
        }

        private MethodInfo Helper(string name, Type argument)
            => typeof(WriteHelpers<,>).MakeGenericType(_writerType, _nameType).GetMethod(name)!.MakeGenericMethod(argument);
    }
}
