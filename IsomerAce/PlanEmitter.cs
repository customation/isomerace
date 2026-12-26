using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>A compiled mapping method, and the target members it found no source for.</summary>
internal sealed record CompiledMap<TSource, TTarget>(Func<TSource, TTarget> Map, string[] Unmapped);

/// <summary>
/// Writes a plan down as IL: the method that makes a <c>TTarget</c> from a
/// <c>TSource</c>, for any source.
/// </summary>
/// <remarks>
/// The method is <c>TTarget Map(object[] constants, TSource source)</c>, bound
/// to its constants so callers see a <c>Func&lt;TSource, TTarget&gt;</c>. For
/// an object it reads, in C# terms:
/// <code>
/// arg0 = (value 0 of the source, converted);           // constructor parameters
/// result = new TTarget(arg0, ...);
/// result.Name = (value 1 of the source, converted);    // then members
/// customer = new Customer();                           // an object built from prefixed values
/// customer.Name = (value 2 of the source, converted);
/// result.Customer = customer;
/// return result;
/// </code>
/// What "value n of the source" is, and how to tell that it is missing, is
/// the source's business (<see cref="SourceValue"/>): <c>reader.GetInt32(0)</c>
/// behind <c>!reader.IsDBNull(0)</c> for a column, <c>source.Customer.Name</c>
/// behind <c>source.Customer != null</c> for a member. The code that comes out
/// for a reader is what a method written for readers alone would hold.
/// <para>
/// A missing value from a row, a reader or a dictionary leaves the member as
/// the constructor made it; from an object it sets the member to its type's
/// default. The source says which (<see cref="MapSource.AssignsDefaultWhenMissing"/>).
/// </para>
/// <para>
/// A source with a failure reporter gets a try block around the method and a
/// counter of the value being read; the catch hands both to the reporter,
/// which says which value and member failed.
/// </para>
/// </remarks>
internal static partial class PlanEmitter
{
    private static readonly MethodInfo NoDerivedMapMethod = typeof(PlanEmitter).GetMethod(nameof(NoDerivedMap))!;
    private static readonly MethodInfo NoCollectionMethod = typeof(PlanEmitter).GetMethod(nameof(NoCollection))!;
    private static readonly MethodInfo RefuseMethod = typeof(PlanEmitter).GetMethod(nameof(Refuse))!;

    /// <summary>The method that creates a <typeparamref name="TTarget"/>.</summary>
    public static CompiledMap<TSource, TTarget> Create<TSource, TTarget>(MapSource source, MapOptions options)
    {
        Type target = typeof(TTarget);

        // skipVisibility: neither type, nor the target's setters, need be visible from here.
        DynamicMethod method = new($"Map{typeof(TSource).Name}To{target.Name}", target, [typeof(object?[]), typeof(TSource)],
            typeof(PlanEmitter).Module, skipVisibility: true);

        Emitter emitter = new(method.GetILGenerator(), source, typeof(TSource), target, options);
        emitter.EmitCreate();

        return new CompiledMap<TSource, TTarget>(
            (Func<TSource, TTarget>)method.CreateDelegate(typeof(Func<TSource, TTarget>), emitter.Constants()),
            emitter.Unmapped);
    }

    /// <summary>
    /// The method that creates a <paramref name="target"/> from a reader: <c>TTarget Map(object[] constants, ref TReader reader)</c>,
    /// bound to its constants as the delegate type <paramref name="read"/> says. The reader may be a class or a struct,
    /// and a ref struct too: it is only ever passed on by reference.
    /// </summary>
    /// <param name="source">The source the target is read from.</param>
    /// <param name="reader">The type of the reader.</param>
    /// <param name="read">The delegate type of the method, closed over <paramref name="target"/>.</param>
    /// <param name="target">What is made.</param>
    public static Delegate CreateReading(MapSource source, Type reader, Type read, Type target)
    {
        DynamicMethod method = new($"Read{target.Name}", target, [typeof(object?[]), reader.MakeByRefType()],
            typeof(PlanEmitter).Module, skipVisibility: true);

        Emitter emitter = new(method.GetILGenerator(), source, reader, target, MapOptions.None);
        emitter.EmitCreate();

        return method.CreateDelegate(read, emitter.Constants());
    }

    /// <summary>The method that sets the members of an existing <typeparamref name="TTarget"/>.</summary>
    public static Action<TSource, TTarget> Fill<TSource, TTarget>(MapSource source, MapOptions options)
    {
        Type target = typeof(TTarget);

        if (target.IsValueType || source.IsSingle(target))
        {
            throw new InvalidOperationException(
                $"{typeof(TSource).Name} cannot be mapped onto an existing {target.Name}: both must be objects, and the target a class.");
        }

        DynamicMethod method = new($"Fill{target.Name}From{typeof(TSource).Name}", typeof(void),
            [typeof(object?[]), typeof(TSource), target], typeof(PlanEmitter).Module, skipVisibility: true);

        Emitter emitter = new(method.GetILGenerator(), source, typeof(TSource), target, options);
        emitter.EmitFill();

        return (Action<TSource, TTarget>)method.CreateDelegate(typeof(Action<TSource, TTarget>), emitter.Constants());
    }

    /// <summary>
    /// The method that gives an existing <typeparamref name="TTarget"/> the objects of <paramref name="plan"/> that are
    /// built from prefixed values, and nothing else.
    /// </summary>
    /// <param name="source">The source the plan is made for.</param>
    /// <param name="plan">The plan; its other members are not assigned.</param>
    /// <param name="filled">Whether the target is the caller's, whose objects are filled in place, as opposed to one just made.</param>
    public static Action<TSource, TTarget> Complete<TSource, TTarget>(MapSource source, ObjectPlan plan, bool filled)
    {
        DynamicMethod method = new($"Complete{typeof(TTarget).Name}From{typeof(TSource).Name}", typeof(void),
            [typeof(object?[]), typeof(TSource), typeof(TTarget)], typeof(PlanEmitter).Module, skipVisibility: true);

        Emitter emitter = new(method.GetILGenerator(), source, typeof(TSource), typeof(TTarget), MapOptions.None);
        emitter.EmitComplete(plan with { Members = Array.FindAll(plan.Members, member => member.Value is BuildPlan) }, filled);

        return (Action<TSource, TTarget>)method.CreateDelegate(typeof(Action<TSource, TTarget>), emitter.Constants());
    }

    /// <summary>
    /// The method that folds many <typeparamref name="TSource"/> items into
    /// fewer <typeparamref name="TTarget"/> objects, or null when the target
    /// collects nothing from this source.
    /// </summary>
    /// <remarks>
    /// The method is <c>void Step(object[] constants, TSource source, object[] state)</c>.
    /// For orders with lines it reads, in C# terms:
    /// <code>
    /// roots = (FoldRoots&lt;int, Order&gt;)state[0];
    /// if (source has no order key) return;
    /// key = (the order's key);
    /// if (!roots.Find(key)) { order = new Order(); ...its members...; roots.Add(order); }
    /// order = roots.Current;
    /// if (source has no line key) return;
    /// line = new Line(); ...its members...;
    /// order.Lines.Add(line);
    /// </code>
    /// An order that is there already is not read again: only its key is.
    /// </remarks>
    public static CompiledFold<TSource, TTarget>? Fold<TSource, TTarget>(MapSource source, MapOptions options)
    {
        Type target = typeof(TTarget);

        // A pair with derived pairs maps each object as its own class, and one that preserves
        // references gives each source object its one target. A fold does neither.
        if (!source.Folds || target.IsValueType || source.IsSingle(target)
            || options.Derived.Count > 0 || options.PreserveReferences
            || Planner.Plan(target, source, options) is not ObjectPlan { Collections.Length: > 0 } root)
        {
            return null;
        }

        DynamicMethod method = new($"Fold{typeof(TSource).Name}Into{target.Name}", typeof(void),
            [typeof(object?[]), typeof(TSource), typeof(object[])], typeof(PlanEmitter).Module, skipVisibility: true);

        Emitter emitter = new(method.GetILGenerator(), source, typeof(TSource), target, options);
        emitter.EmitStep(root);

        return new CompiledFold<TSource, TTarget>(
            method.CreateDelegate<Action<TSource, object[]>>(emitter.Constants()), emitter.Levels);
    }

    /// <summary>Why an item is refused, with what to do about it; null for an item that is not refused.</summary>
    public static string? Advised(string? why, string advice) => why == null ? null : why + advice;

    /// <summary>Called by a compiled method of a source that refuses items: a text is why the item is refused.</summary>
    public static void Refuse(string? why)
    {
        if (why != null)
        {
            throw new ItemRefusedException(why);
        }
    }

    /// <summary>Called by a compiled method for a collection member that holds no collection and cannot be given one.</summary>
    public static Exception NoCollection(string member)
        => new InvalidOperationException($"{member} is null and cannot be set.");

    /// <summary>
    /// For a source's failure reporter: what the compiled method was doing at
    /// <paramref name="step"/>, in words. "Column 'Id' (String) could not be
    /// read into Product.Id (Int32)".
    /// </summary>
    public static string Describe(int step, object?[] constants)
    {
        List<string> descriptions = (List<string>)constants[0]!;
        return (uint)step < (uint)descriptions.Count ? descriptions[step] : "The object could not be constructed";
    }

    /// <summary>Called by a compiled method whose target is abstract, for a source no derived pair takes.</summary>
    public static Exception NoDerivedMap(object source, Type target)
        => new InvalidOperationException(
            $"{source.GetType().Name} cannot be mapped to {target.Name}: the target is abstract and no derived pair is registered for this source.");

    private sealed partial class Emitter
    {
        private readonly ILGenerator _il;
        private readonly EmitContext _context;
        private readonly MapSource _source;
        private readonly Type _sourceType;
        private readonly Type _target;
        private readonly MapOptions _options;

        /// <summary>Per value read, what to say when it fails. Slot 0 of the constants, for sources that report failures; slot 1 is the reporter's state, if it has one.</summary>
        private readonly List<string> _descriptions = [];
        private LocalBuilder? _current;

        public Emitter(ILGenerator il, MapSource source, Type sourceType, Type target, MapOptions options)
        {
            _il = il;
            _context = new EmitContext(il);
            _source = source;
            _sourceType = sourceType;
            _target = target;
            _options = options;

            if (source.FailureReporter != null)
            {
                _context.Reserve(_descriptions);

                if (source.ReporterState is { } state)
                {
                    _context.Reserve(state);
                }
            }
        }

        public string[] Unmapped { get; private set; } = [];

        public object?[] Constants() => _context.Constants();

        public void EmitCreate()
        {
            LocalBuilder result = _il.DeclareLocal(_target);
            bool single = _source.IsSingle(_target);
            object? prefixed = single ? null : PrefixedKeysOf();

            // A null item holds nothing: a single value is not read from it either.
            EmitReturnIfSourceNull(result);

            // A null item gives null where the target has one; a target without one reads it as any other item.
            if (!_target.IsValueType || Nullable.GetUnderlyingType(_target) != null)
            {
                EmitReturnIfItemIsNull(result);
            }

            if (!single)
            {
                EmitDerived(fill: false);

                if ((_target.IsAbstract || _target.IsInterface) && _options.Derived.Count > 0)
                {
                    _il.Emit(OpCodes.Ldarg_1);
                    _il.Emit(OpCodes.Ldtoken, _target);
                    _il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
                    _il.Emit(OpCodes.Call, NoDerivedMapMethod);
                    _il.Emit(OpCodes.Throw);
                    return;
                }
            }

            bool ahead = prefixed != null && (_options.PreserveReferences || TextTypes.IsKnown(_target));

            if (ahead)
            {
                EmitPrefixedAhead(prefixed!);
            }

            bool preserve = !single && _options.PreserveReferences && !_sourceType.IsValueType && !_target.IsValueType;
            if (preserve)
            {
                // if (MapContext.TryGet(source, out result)) return result;
                Label unseen = _il.DefineLabel();
                _il.Emit(OpCodes.Ldarg_1);
                _il.Emit(OpCodes.Ldloca, result);
                _il.Emit(OpCodes.Call, typeof(MapContext).GetMethod(nameof(MapContext.TryGet))!.MakeGenericMethod(_target));
                _il.Emit(OpCodes.Brfalse, unseen);
                _il.Emit(OpCodes.Ldloc, result);
                _il.Emit(OpCodes.Ret);
                _il.MarkLabel(unseen);
            }

            TargetPlan plan = Planner.Plan(_target, _source, _options);

            // Outside the try block: the method that made the call names the member, or the root's entry point names the type.
            if (plan is ObjectPlan && _source.RefusesItems)
            {
                EmitRefusal();
            }

            BeginBody();

            // A source that meets the values in its own order reads them first, into locals the body then loads.
            if (plan is ObjectPlan && _source.ReadsAhead)
            {
                _source.EmitReads(_context, (ObjectPlan)plan, new StepNotes(EmitCurrent, EmitStep));
            }

            switch (plan)
            {
                case SinglePlan value:
                    // Stays default when there is no value.
                    Label done = _il.DefineLabel();
                    EmitToLocal(value.Value, result, done);
                    _il.MarkLabel(done);
                    break;

                case TuplePlan tuple:
                    foreach ((FieldInfo item, ReadPlan value) in tuple.Items)
                    {
                        EmitAssign(value, () => _il.Emit(OpCodes.Ldloca, result), () => _il.Emit(OpCodes.Stfld, item),
                            item.FieldType, keepWhenMissing: true);
                    }

                    break;

                case ObjectPlan obj:
                    Unmapped = obj.Unmapped;
                    bool counted = prefixed != null && !ahead && EmitCountFound(obj);
                    EmitConstruct(obj, result);

                    if (preserve)
                    {
                        // Before the members: one of them may lead back to this source.
                        _il.Emit(OpCodes.Ldarg_1);
                        _il.Emit(OpCodes.Ldloc, result);
                        _il.Emit(OpCodes.Call, typeof(MapContext).GetMethod(nameof(MapContext.Add))!.MakeGenericMethod(_target));
                    }

                    EmitMembers(obj, () => _il.Emit(_target.IsValueType ? OpCodes.Ldloca : OpCodes.Ldloc, result));

                    // One item on its own: each collection gets the one element the item holds.
                    EmitReadyCollections(obj, result);
                    EmitCollections(obj, result, fold: false);

                    if (prefixed != null && !ahead)
                    {
                        // result = keys.Complete(source, result); when the dictionary has more than was asked for.
                        EmitPrefixed(prefixed, counted, "Complete", () => _il.Emit(OpCodes.Ldloc, result), () => _il.Emit(OpCodes.Stloc, result));
                    }

                    break;
            }

            EndBody();
            _il.Emit(OpCodes.Ldloc, result);
            _il.Emit(OpCodes.Ret);
        }

        /// <summary>The classes of the state's objects, in the order of their slots.</summary>
        public Type[] Levels => [.. _levels];

        private readonly List<Type> _levels = [];

        /// <summary>
        /// The step of a fold: finds or makes the outermost object of the
        /// item's key, then gives each collection the element the item holds.
        /// </summary>
        public void EmitStep(ObjectPlan root)
        {
            // An item that is null holds nothing.
            EmitReturnIfSourceNull(null);
            EmitReturnIfItemIsNull(null);
            BeginBody();
            EmitRootRefusal();

            Label end = _il.DefineLabel();
            LocalBuilder item = _il.DeclareLocal(_target);
            Type level = typeof(FoldRoots<,>).MakeGenericType(root.Key!.Type, _target);
            LocalBuilder roots = EmitLevel(level);

            // An item without the key holds no object.
            LocalBuilder key = EmitKey(root.Key, end, out LocalBuilder[] parts);
            EmitFindOrMake(roots, level, item, () => _il.Emit(OpCodes.Ldloc, key), () =>
            {
                ObjectPlan made = Reusing(root, root.Key, parts);
                EmitConstruct(made, item);
                EmitMembers(made, () => _il.Emit(OpCodes.Ldloc, item));
                EmitReadyCollections(root, item);
            });

            EmitCollections(root, item, fold: true);

            _il.MarkLabel(end);
            EndBody();
            _il.Emit(OpCodes.Ret);
        }

        /// <summary>level = (Level)state[n]; for the next free n.</summary>
        private LocalBuilder EmitLevel(Type level)
        {
            LocalBuilder local = _il.DeclareLocal(level);
            _il.Emit(OpCodes.Ldarg_2);
            _il.Emit(OpCodes.Ldc_I4, _levels.Count);
            _il.Emit(OpCodes.Ldelem_Ref);
            _il.Emit(OpCodes.Castclass, level);
            _il.Emit(OpCodes.Stloc, local);
            _levels.Add(level);
            return local;
        }

        /// <summary>if (!level.Find(key)) { make; level.Add(item); } item = level.Current;</summary>
        /// <param name="level">The level object.</param>
        /// <param name="type">Its class.</param>
        /// <param name="item">Takes the object.</param>
        /// <param name="loadKey">Pushes what Find takes.</param>
        /// <param name="make">Builds a new object into <paramref name="item"/>.</param>
        private void EmitFindOrMake(LocalBuilder level, Type type, LocalBuilder item, Action loadKey, Action make)
        {
            Label known = _il.DefineLabel();
            Label have = _il.DefineLabel();

            _il.Emit(OpCodes.Ldloc, level);
            loadKey();
            _il.Emit(OpCodes.Call, type.GetMethod("Find")!);
            _il.Emit(OpCodes.Brtrue, known);

            make();
            _il.Emit(OpCodes.Ldloc, level);
            _il.Emit(OpCodes.Ldloc, item);
            _il.Emit(OpCodes.Call, type.GetMethod("Add")!);
            _il.Emit(OpCodes.Br, have);

            _il.MarkLabel(known);
            _il.Emit(OpCodes.Ldloc, level);
            _il.Emit(OpCodes.Call, type.GetProperty("Current")!.GetMethod!);
            _il.Emit(OpCodes.Stloc, item);
            _il.MarkLabel(have);
        }

        /// <summary>
        /// key = (the key's parts); or a branch to <paramref name="missing"/>
        /// when a part is not there.
        /// </summary>
        /// <param name="key">The key to read.</param>
        /// <param name="missing">Where to go when the item has no such key.</param>
        /// <param name="parts">The locals the parts were read into.</param>
        private LocalBuilder EmitKey(KeyPlan key, Label missing, out LocalBuilder[] parts)
        {
            parts = new LocalBuilder[key.Parts.Length];

            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = _il.DeclareLocal(key.Parts[i].To);
                EmitToLocal(key.Parts[i], parts[i], missing);

                if (!key.Parts[i].To.IsValueType && key.Parts[i].Value.CanBeNull)
                {
                    _il.Emit(OpCodes.Ldloc, parts[i]);
                    _il.Emit(OpCodes.Brfalse, missing);
                }
            }

            if (parts.Length == 1)
            {
                return parts[0];
            }

            LocalBuilder whole = _il.DeclareLocal(key.Type);

            foreach (LocalBuilder part in parts)
            {
                _il.Emit(OpCodes.Ldloc, part);
            }

            _il.Emit(OpCodes.Newobj, key.Type.GetConstructor([.. key.Parts.Select(part => part.To)])!);
            _il.Emit(OpCodes.Stloc, whole);
            return whole;
        }

        /// <summary>
        /// For each collection of <paramref name="plan"/>: the element this
        /// item holds, added to the collection of <paramref name="owner"/>.
        /// </summary>
        /// <remarks>
        /// An item holds an element when it has the element's key. When
        /// folding, an element that can come in several items is looked up
        /// first, and only made when it is new.
        /// </remarks>
        /// <param name="plan">The object whose collections are filled.</param>
        /// <param name="owner">That object.</param>
        /// <param name="fold">Whether this is the step of a fold, as opposed to one item on its own.</param>
        private void EmitCollections(ObjectPlan plan, LocalBuilder owner, bool fold)
        {
            foreach (CollectPlan collection in plan.Collections)
            {
                ObjectPlan element = collection.Element;
                Label none = _il.DefineLabel();
                LocalBuilder item = _il.DeclareLocal(element.Target);
                // What makes an item hold an element is the element's key.
                LocalBuilder key = EmitKey(element.Key!, none, out LocalBuilder[] parts);
                ObjectPlan made = Reusing(element, element.Key!, parts);

                void Make()
                {
                    EmitConstruct(made, item);
                    EmitMembers(made, () => EmitOwner(item));
                    EmitReadyCollections(element, item);
                    EmitAdd(collection, owner, item);
                }

                if (fold && collection.MayRepeat)
                {
                    Type level = typeof(FoldChildren<,>).MakeGenericType(element.Key!.Type, element.Target);
                    LocalBuilder children = EmitLevel(level);

                    EmitFindOrMake(children, level, item, () =>
                    {
                        // Known by reference: a struct is a copy each time, and the collection it holds is not.
                        EmitOwner(owner);

                        if (owner.LocalType.IsValueType)
                        {
                            EmitGet(collection.Member);
                        }

                        _il.Emit(OpCodes.Ldloc, key);
                    }, Make);
                }
                else
                {
                    Make();
                }

                EmitCollections(element, item, fold);
                _il.MarkLabel(none);
            }
        }

        /// <summary>
        /// The plan with the key's values taken from the locals they were read
        /// into, where a member or a constructor parameter takes one too: the
        /// key is then read from the source once.
        /// </summary>
        private static ObjectPlan Reusing(ObjectPlan plan, KeyPlan key, LocalBuilder[] parts)
        {
            ValuePlan? Swap(ValuePlan? value)
            {
                if (value is ReadPlan { Boxed: false } read)
                {
                    for (int i = 0; i < parts.Length; i++)
                    {
                        // Not where the source has the key as a nullable value: the local holds the value itself.
                        if (Equals(read.Value, key.Parts[i].Value) && read.Value.Type == parts[i].LocalType)
                        {
                            return read with { Value = new ReadValue(read.Value, parts[i]) };
                        }
                    }
                }

                return value;
            }

            return plan with
            {
                Arguments = [.. plan.Arguments.Select(Swap)],
                Members = [.. plan.Members.Select(member => member with { Value = Swap(member.Value)! })],
            };
        }

        /// <summary>A value that has been read into a local already, and is there.</summary>
        private sealed class ReadValue(SourceValue original, LocalBuilder local) : SourceValue
        {
            public override Type Type => original.Type;

            public override string Description => original.Description;

            public override int Order => original.Order;

            public override bool CanBeNull => false;

            public override void EmitLoad(EmitContext context) => context.IL.Emit(OpCodes.Ldloc, local);
        }

        /// <summary>
        /// if (owner.Lines == null) owner.Lines = new List&lt;Line&gt;(); for each
        /// collection of the plan. A constructor may have made it already.
        /// </summary>
        private void EmitReadyCollections(ObjectPlan plan, LocalBuilder owner)
        {
            foreach (CollectPlan collection in plan.Collections)
            {
                CollectionMember member = collection.Member;
                Label ready = _il.DefineLabel();

                EmitNote($"{member.Describe()} could not be made ready");
                EmitOwner(owner);
                EmitGet(member);
                _il.Emit(OpCodes.Brtrue, ready);

                if (member.CanSet)
                {
                    EmitOwner(owner);
                    _il.Emit(OpCodes.Newobj, member.Constructor);

                    if (member.Field != null)
                    {
                        _il.Emit(OpCodes.Stfld, member.Field);
                    }
                    else
                    {
                        _il.Emit(owner.LocalType.IsValueType ? OpCodes.Call : OpCodes.Callvirt, member.Setter!);
                    }
                }
                else
                {
                    _il.Emit(OpCodes.Ldstr, member.Describe());
                    _il.Emit(OpCodes.Call, NoCollectionMethod);
                    _il.Emit(OpCodes.Throw);
                }

                _il.MarkLabel(ready);
            }
        }

        /// <summary>owner.Lines.Add(item);</summary>
        private void EmitAdd(CollectPlan collection, LocalBuilder owner, LocalBuilder item)
        {
            CollectionMember member = collection.Member;

            EmitNote($"A {collection.Element.Target.Name} could not be added to {member.Describe()}");
            EmitOwner(owner);
            EmitGet(member);

            if (member.AddThrough != null)
            {
                _il.Emit(OpCodes.Castclass, member.AddThrough);
            }

            _il.Emit(OpCodes.Ldloc, item);
            _il.Emit(OpCodes.Callvirt, member.Add);

            if (member.Add.ReturnType != typeof(void))
            {
                _il.Emit(OpCodes.Pop);
            }
        }

        /// <summary>With the owner on the stack: its collection.</summary>
        private void EmitGet(CollectionMember member)
        {
            if (member.Field != null)
            {
                _il.Emit(OpCodes.Ldfld, member.Field);
            }
            else
            {
                _il.Emit(member.Member.DeclaringType!.IsValueType ? OpCodes.Call : OpCodes.Callvirt, member.Getter!);
            }
        }

        /// <summary>Pushes the object in a local, to read or assign a member of: of a struct its address.</summary>
        private void EmitOwner(LocalBuilder owner) => _il.Emit(owner.LocalType.IsValueType ? OpCodes.Ldloca : OpCodes.Ldloc, owner);

        /// <summary>Notes what is being done, for sources that report their failures.</summary>
        private void EmitNote(string description)
        {
            if (_current != null)
            {
                _descriptions.Add(description);
                EmitCurrent(_descriptions.Count - 1);
            }
        }

        public void EmitFill()
        {
            EmitReturnIfSourceNull(null);
            EmitReturnIfItemIsNull(null);
            EmitDerived(fill: true);

            ObjectPlan plan = Planner.Members(_target, _source, _options);
            object? prefixed = PrefixedKeysOf();
            BeginBody();
            EmitRootRefusal();
            bool counted = prefixed != null && EmitCountFound(plan);
            EmitMembers(plan, () => _il.Emit(OpCodes.Ldarg_2), existing: true);

            if (prefixed != null)
            {
                EmitPrefixed(prefixed, counted, "Fill", () => _il.Emit(OpCodes.Ldarg_2), static () => { });
            }

            EndBody();
            _il.Emit(OpCodes.Ret);
        }

        /// <summary>The body of <see cref="PlanEmitter.Complete{TSource, TTarget}"/>.</summary>
        public void EmitComplete(ObjectPlan plan, bool filled)
        {
            BeginBody();
            EmitMembers(plan, () => _il.Emit(OpCodes.Ldarg_2), existing: filled);
            EndBody();
            _il.Emit(OpCodes.Ret);
        }

        /// <summary>The <see cref="PrefixedKeys{TSource, TTarget}"/> of a dictionary on its own whose target can hold objects built from keys; null for any other source and target.</summary>
        private object? PrefixedKeysOf()
            => _source is DictionarySource { HasPrefixedValues: false } && !_sourceType.IsValueType && Planner.Prefixes(_target, _options) is { Length: > 0 } prefixes
                ? Activator.CreateInstance(typeof(PrefixedKeys<,>).MakeGenericType(_sourceType, _target), prefixes, _options)
                : null;

        /// <summary>
        /// Counts the keys the plan finds, so that a dictionary whose every key is found is not looked at again. Not
        /// where two values ask for one name, which would count a key twice; false then. Nor is a dictionary looked at
        /// again that has a key of its own for each member that could be built from others.
        /// </summary>
        private bool EmitCountFound(ObjectPlan plan)
        {
            SourceValue[] values = [.. plan.Arguments.Concat(plan.Members.Select(member => member.Value)).OfType<ReadPlan>().Select(read => read.Value).Where(value => value is INamedValue)];
            string[][] names = [.. values.Select(value => ((INamedValue)value).Names.Distinct(StringComparer.OrdinalIgnoreCase).ToArray())];

            if (names.Sum(asked => asked.Length) != names.SelectMany(asked => asked).Distinct(StringComparer.OrdinalIgnoreCase).Count())
            {
                return false;
            }

            string[] built = [.. Planner.Prefixes(_target, _options).Select(prefix => prefix.Name)];
            bool IsFor(int value, string name) => names[value].Contains(name, StringComparer.OrdinalIgnoreCase);
            SourceValue[] parts = [.. values.Where((_, value) => Array.Exists(built, name => IsFor(value, name)))];

            // One that has no value of its own in the plan, a parameter of another constructor, is always looked for.
            bool complete = Array.TrueForAll(built, name => Enumerable.Range(0, values.Length).Any(value => IsFor(value, name)));
            ((DictionarySource)_source).EmitCountFound(_context, complete ? parts : []);
            return true;
        }

        /// <summary>if (source.Count != found) target = keys.Method(source, target);</summary>
        private void EmitPrefixed(object keys, bool counted, string method, Action load, Action store)
        {
            Label all = _il.DefineLabel();

            if (counted)
            {
                ((DictionarySource)_source).EmitIfAllFound(_context, all);
            }

            EmitUnlessKeysMayStart(keys, all);
            _context.EmitConstant(keys, keys.GetType());
            _il.Emit(OpCodes.Ldarg_1);
            load();
            _il.Emit(OpCodes.Call, keys.GetType().GetMethod(method)!);
            store();
            _il.MarkLabel(all);
        }

        /// <summary>if (!KeyStarts.MayStart(source, keys.Starts)) goto none; for the framework's own dictionary, whose keys are looked through without a call for each.</summary>
        private void EmitUnlessKeysMayStart(object keys, Label none)
        {
            if (KeyStarts.IsAskedFirst(_sourceType))
            {
                _il.Emit(OpCodes.Ldarg_1);
                _context.EmitConstant(keys.GetType().GetProperty("Starts")!.GetValue(keys)!, typeof(KeyStarts));
                _il.Emit(OpCodes.Call, typeof(KeyStarts).GetMethod(nameof(KeyStarts.MayStart))!.MakeGenericMethod(_sourceType.GenericTypeArguments[1]));
                _il.Emit(OpCodes.Brfalse, none);
            }
        }

        /// <summary>
        /// if (keys.Whole(source) is { } map) return map(source); where the object must be right from the start:
        /// it is remembered before its members are read, or the keys tell which constructor makes it.
        /// </summary>
        private void EmitPrefixedAhead(object keys)
        {
            Type whole = typeof(Func<,>).MakeGenericType(_sourceType, _target);
            LocalBuilder map = _il.DeclareLocal(whole);
            Label none = _il.DefineLabel();
            EmitUnlessKeysMayStart(keys, none);
            _context.EmitConstant(keys, keys.GetType());
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Call, keys.GetType().GetMethod("Whole")!);
            _il.Emit(OpCodes.Stloc, map);
            EmitBranchUnless(map, none);
            _il.Emit(OpCodes.Ldloc, map);
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Callvirt, whole.GetMethod("Invoke")!);
            _il.Emit(OpCodes.Ret);
            _il.MarkLabel(none);
        }

        /// <summary>What the source needs first, and the try block for sources that report their failures.</summary>
        private void BeginBody()
        {
            _source.EmitBegin(_context);

            if (_source.FailureReporter != null)
            {
                _current = _il.DeclareLocal(typeof(int));
                _il.BeginExceptionBlock();
            }
        }

        private void EndBody()
        {
            if (_current == null)
            {
                return;
            }

            _il.BeginCatchBlock(typeof(Exception));
            _il.Emit(OpCodes.Ldloc, _current);
            _il.Emit(OpCodes.Ldarg_0);
            _il.Emit(OpCodes.Call, _source.FailureReporter!);
            _il.Emit(OpCodes.Throw);
            _il.EndExceptionBlock();
        }

        private void EmitReturnIfSourceNull(LocalBuilder? result)
        {
            if (!_source.CanBeNull || _sourceType.IsValueType)
            {
                return;
            }

            Label present = _il.DefineLabel();
            _il.Emit(OpCodes.Ldarg_1);
            _il.Emit(OpCodes.Brtrue, present);

            if (result != null)
            {
                _il.Emit(OpCodes.Ldloc, result);
            }

            _il.Emit(OpCodes.Ret);
            _il.MarkLabel(present);
        }

        /// <summary>
        /// if (source.IsNull(item)) return; for a source with a null test of its
        /// own, which is asked after the null reference is ruled out. Nothing for a source without one.
        /// </summary>
        private void EmitReturnIfItemIsNull(LocalBuilder? result)
        {
            if (!_source.TestsNull)
            {
                return;
            }

            Label present = _il.DefineLabel();
            _source.EmitIsNull(_context);
            _il.Emit(OpCodes.Brfalse, present);

            if (result != null)
            {
                _il.Emit(OpCodes.Ldloc, result);
            }

            _il.Emit(OpCodes.Ret);
            _il.MarkLabel(present);
        }

        /// <summary>PlanEmitter.Refuse(source.NotAnObject(item)); for a source that refuses items.</summary>
        private void EmitRefusal()
        {
            _source.EmitRefusal(_context);

            if (TextTypes.LacksReader(_target))
            {
                _il.Emit(OpCodes.Ldstr, " " + TextTypes.Advice(_target));
                _il.Emit(OpCodes.Call, typeof(PlanEmitter).GetMethod(nameof(Advised))!);
            }

            _il.Emit(OpCodes.Call, RefuseMethod);
        }

        /// <summary>
        /// The refusal in a method that only the root of a mapping calls (a fill, a
        /// step of a fold), inside its try block: the source reports it as "Order
        /// could not be read" and the text.
        /// </summary>
        private void EmitRootRefusal()
        {
            if (!_source.RefusesItems)
            {
                return;
            }

            EmitNote($"{Routes.Name(_target)} could not be read");
            EmitRefusal();
        }

        /// <summary>
        /// if (source is DerivedSource derived) return Mapper&lt;DerivedSource, DerivedTarget&gt;.Map(derived);
        /// for each registered derived pair. When filling, the target must be of the derived target class too.
        /// </summary>
        private void EmitDerived(bool fill)
        {
            foreach ((Type derivedSource, Type derivedTarget) in _options.Derived)
            {
                Type pair = typeof(Mapper<,>).MakeGenericType(derivedSource, derivedTarget);
                Label next = _il.DefineLabel();

                _il.Emit(OpCodes.Ldarg_1);
                _il.Emit(OpCodes.Isinst, derivedSource);
                _il.Emit(OpCodes.Brfalse, next);

                if (fill)
                {
                    _il.Emit(OpCodes.Ldarg_2);
                    _il.Emit(OpCodes.Isinst, derivedTarget);
                    _il.Emit(OpCodes.Brfalse, next);
                }

                _il.Emit(OpCodes.Ldarg_1);
                _il.Emit(OpCodes.Castclass, derivedSource);

                if (fill)
                {
                    _il.Emit(OpCodes.Ldarg_2);
                    _il.Emit(OpCodes.Castclass, derivedTarget);
                    _il.Emit(OpCodes.Call, pair.GetMethod("Map", BindingFlags.NonPublic | BindingFlags.Static, null, [derivedSource, derivedTarget], null)!);
                    _il.Emit(OpCodes.Pop);
                }
                else
                {
                    _il.Emit(OpCodes.Call, pair.GetMethod("Map", BindingFlags.NonPublic | BindingFlags.Static, null, [derivedSource], null)!);
                }

                _il.Emit(OpCodes.Ret);
                _il.MarkLabel(next);
            }
        }

        /// <summary>result = new Target(arguments); the arguments read in the source's order.</summary>
        private void EmitConstruct(ObjectPlan plan, LocalBuilder result)
        {
            if (plan.Constructor == null)
            {
                return;
            }

            Parts parts = new();
            LocalBuilder[] arguments = CollectArguments(plan, parts, arrived: null, existing: null, waiting: null);
            EmitParts(parts);
            EmitCurrent(-1);

            foreach (LocalBuilder argument in arguments)
            {
                _il.Emit(OpCodes.Ldloc, argument);
            }

            _il.Emit(OpCodes.Newobj, plan.Constructor);
            _il.Emit(OpCodes.Stloc, result);
        }

        /// <summary>The reads in the order the source wants them; as they are for a source without one.</summary>
        private IEnumerable<T> InOrder<T>(List<T> items, Func<T, ReadPlan> read)
            => _source.ReadsInOrder ? items.OrderBy(item => read(item).Value.Order) : items;

        private void EmitStore(TargetMember member, Type owner)
        {
            if (member.Field != null)
            {
                _il.Emit(OpCodes.Stfld, member.Field);
            }
            else
            {
                _il.Emit(owner.IsValueType ? OpCodes.Call : OpCodes.Callvirt, member.Setter!);
            }
        }

        /// <summary>
        /// Assigns one value. When the value is missing the target keeps what
        /// it has (<paramref name="keepWhenMissing"/>) or gets its type's default.
        /// </summary>
        /// <param name="read">The value.</param>
        /// <param name="loadOwner">Pushes the object, or the address of the struct, to assign on.</param>
        /// <param name="store">With owner and value on the stack: assigns.</param>
        /// <param name="type">The type of what is assigned.</param>
        /// <param name="keepWhenMissing">Whether a missing value leaves the target alone.</param>
        private void EmitAssign(ReadPlan read, Action loadOwner, Action store, Type type, bool keepWhenMissing)
        {
            Label skip = _il.DefineLabel();

            if (keepWhenMissing)
            {
                EmitCurrent(read);
                read.Value.EmitProbe(_context, skip);
                EmitLook(read, skip);

                if (read.MaySkip)
                {
                    LocalBuilder value = _il.DeclareLocal(type);
                    EmitValue(read, skip);
                    _il.Emit(OpCodes.Stloc, value);
                    loadOwner();
                    _il.Emit(OpCodes.Ldloc, value);
                }
                else
                {
                    loadOwner();
                    EmitValue(read, skip);
                }

                store();
                _il.MarkLabel(skip);
            }
            else if (!read.Value.HasProbe && !read.MaySkip && _fitting == null)
            {
                // Always there: straight from the source into the member.
                EmitCurrent(read);
                loadOwner();
                EmitValue(read, skip);
                store();
            }
            else
            {
                LocalBuilder value = _il.DeclareLocal(type);
                EmitToLocal(read, value, skip);
                _il.MarkLabel(skip);
                loadOwner();
                _il.Emit(OpCodes.Ldloc, value);
                store();
            }
        }

        /// <summary>destination = value; or a branch to <paramref name="skip"/> when there is none.</summary>
        private void EmitToLocal(ReadPlan read, LocalBuilder destination, Label skip)
        {
            EmitCurrent(read);
            read.Value.EmitProbe(_context, skip);
            EmitLook(read, skip);
            EmitValue(read, skip);
            _il.Emit(OpCodes.Stloc, destination);
        }

        /// <summary>
        /// Pushes the value, loaded and converted. Follows the value's probe.
        /// Branches to <paramref name="skip"/> (stack as before) only for a
        /// read that <see cref="ReadPlan.MaySkip"/>.
        /// </summary>
        private void EmitValue(ReadPlan read, Label skip)
        {
            if (_looked is { } looked)
            {
                _looked = null;
                _il.Emit(OpCodes.Ldloc, looked);
                _il.Emit(OpCodes.Call, read.Conversion.Method!);
                return;
            }

            if (read.Boxed)
            {
                read.Value.EmitLoadBoxed(_context);

                if (read.Conversion.Kind == ConversionKind.Runtime)
                {
                    _il.Emit(OpCodes.Call, read.Conversion.Method!);
                }

                return;
            }

            read.Value.EmitLoad(_context);

            Type from = read.Value.Type, to = read.To;

            if (read.EmptyForNull != null)
            {
                EmitOrEmpty(read);
                return;
            }

            if (read.Conversion.Kind == ConversionKind.Copy)
            {
                // Takes a null and gives null.
                _il.Emit(OpCodes.Call, read.Conversion.Method!);
                return;
            }

            if (ValueConversion.IsAssignable(from, to))
            {
                EmitBoxIfNeeded(from, to);
                return;
            }

            if (Nullable.GetUnderlyingType(from) is Type fromValue)
            {
                LocalBuilder nullable = _il.DeclareLocal(from);
                _il.Emit(OpCodes.Stloc, nullable);
                _il.Emit(OpCodes.Ldloca, nullable);
                _il.Emit(OpCodes.Call, from.GetProperty("HasValue")!.GetMethod!);
                _il.Emit(OpCodes.Brfalse, skip);
                _il.Emit(OpCodes.Ldloca, nullable);
                _il.Emit(OpCodes.Call, from.GetMethod("GetValueOrDefault", Type.EmptyTypes)!);
                from = fromValue;
            }
            else if (!from.IsValueType && read.Value.CanBeNull)
            {
                LocalBuilder reference = _il.DeclareLocal(from);
                _il.Emit(OpCodes.Stloc, reference);
                _il.Emit(OpCodes.Ldloc, reference);
                _il.Emit(OpCodes.Brfalse, skip);
                _il.Emit(OpCodes.Ldloc, reference);
            }

            switch (read.Conversion.Kind)
            {
                case ConversionKind.Runtime:
                    // Gives the target type itself, nullable or not.
                    EmitBoxIfNeeded(from, typeof(object));
                    _il.Emit(OpCodes.Call, read.Conversion.Method!);
                    return;

                case ConversionKind.Assignable:
                    EmitBoxIfNeeded(from, Nullable.GetUnderlyingType(to) ?? to);
                    break;

                case ConversionKind.SameBits:
                    break;

                default:
                    _il.Emit(OpCodes.Call, read.Conversion.Method!);
                    break;
            }

            if (Nullable.GetUnderlyingType(to) is Type toValue)
            {
                _il.Emit(OpCodes.Newobj, to.GetConstructor([toValue])!);
            }
        }

        /// <summary>
        /// value == null ? empty : convert(value), for a collection with the value on the stack:
        /// null is an empty collection, and no value to skip.
        /// </summary>
        private void EmitOrEmpty(ReadPlan read)
        {
            Label present = _il.DefineLabel();
            Label end = _il.DefineLabel();

            _il.Emit(OpCodes.Dup);
            _il.Emit(OpCodes.Brtrue, present);
            _il.Emit(OpCodes.Pop);
            _il.Emit(OpCodes.Call, read.EmptyForNull!);
            _il.Emit(OpCodes.Br, end);
            _il.MarkLabel(present);

            switch (read.Conversion.Kind)
            {
                case ConversionKind.Assignable:
                    break;

                default:
                    // A copy takes the value as it is; a collection of another type is mapped.
                    _il.Emit(OpCodes.Call, read.Conversion.Method!);
                    break;
            }

            _il.MarkLabel(end);
        }

        private void EmitBoxIfNeeded(Type from, Type to)
        {
            if (from.IsValueType && !to.IsValueType)
            {
                _il.Emit(OpCodes.Box, from);
            }
        }

        /// <summary>Notes which value is being read, for sources that report their failures.</summary>
        private void EmitCurrent(ReadPlan read)
        {
            if (_current != null)
            {
                _descriptions.Add($"{read.Value.Description} could not be read into {read.Target}");
                EmitCurrent(_descriptions.Count - 1);
            }
        }

        /// <summary>Reserves a description of a step, and gives what emits that the method is at it; nothing for a source that does not report.</summary>
        private Action EmitStep(string description)
        {
            if (_current == null)
            {
                return static () => { };
            }

            _descriptions.Add(description);
            int step = _descriptions.Count - 1;
            return () => EmitCurrent(step);
        }

        private void EmitCurrent(int step)
        {
            if (_current != null)
            {
                _il.Emit(OpCodes.Ldc_I4, step);
                _il.Emit(OpCodes.Stloc, _current);
            }
        }
    }
}
