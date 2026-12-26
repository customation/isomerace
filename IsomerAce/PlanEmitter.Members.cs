using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>The members of an object, and the objects put together from prefixed values inside it.</summary>
internal static partial class PlanEmitter
{
    private sealed partial class Emitter
    {
        /// <summary>
        /// What an object and the objects inside it take from the source: every read, to be made in the source's
        /// order, and then what puts each nested object in its place, outermost first.
        /// </summary>
        private sealed class Parts
        {
            public List<(ReadPlan Read, Action Emit)> Reads { get; } = [];

            public List<Action> Placings { get; } = [];

            /// <summary>What is looked at before any value is read: whether the values of an object that is left alone otherwise can be converted.</summary>
            public List<Action> Checks { get; } = [];
        }

        /// <summary>While an object is collected that is left alone where a value has no conversion: the flag that says so. Null in any other.</summary>
        private LocalBuilder? _unfit;

        /// <summary>The flag of the object whose value is being emitted, for a value that is looked at when it is read; else null.</summary>
        private LocalBuilder? _fitting;

        /// <summary>The value that was looked at, boxed; <see cref="EmitValue"/> takes it from here, as some sources give a value once.</summary>
        private LocalBuilder? _looked;

        /// <summary>Where a value goes: a member of an object, or a local that a constructor takes later.</summary>
        /// <param name="Load">Pushes what <paramref name="Store"/> needs under the value; where an object is made on demand, also makes it.</param>
        /// <param name="Store">Stores the value on the stack.</param>
        /// <param name="Type">The type of what is stored.</param>
        /// <param name="Owner">The type of the object that <paramref name="Load"/> pushes; null when it pushes none.</param>
        /// <param name="Arrived">
        /// Notes that a value that is no null has turned up, where missing values are assigned too; null where nothing asks.
        /// </param>
        private readonly record struct Place(Action Load, Action Store, Type Type, Type? Owner = null, Action? Arrived = null);

        /// <summary>An object that is there already when a target is filled, and that its members are taken from.</summary>
        /// <param name="Type">The type of the object.</param>
        /// <param name="Test">Branches to a label when there is none; null where there always is one.</param>
        /// <param name="Load">Pushes the object, or the address of a struct.</param>
        private sealed record Existing(Type Type, Action<Label>? Test, Action Load);

        /// <summary>
        /// owner.Member = value, for the members of the plan and of the objects
        /// built inside it. Every value is assigned in the source's order,
        /// then each nested object is put in its place, innermost first.
        /// </summary>
        /// <remarks>
        /// Where a missing value leaves a member alone (rows), a nested object
        /// is only created when the first of its values turns up, so a row
        /// whose customer columns are all null gets no customer. Where a
        /// missing value assigns the default (objects), a class is created up front.
        /// When an object that is already there is filled
        /// (<paramref name="existing"/>) from such a source, a nested object
        /// it holds is filled in place, and one is only created where it has none.
        /// <para>
        /// A nested struct is built in a local, with a flag beside it that says whether a value has turned up,
        /// where a class has its null. An object that only its constructor makes has its values in locals
        /// until all of them are read. From any source both are put in their place only when one of their
        /// values is there, a null being none: until then the member keeps what it has. A struct starts from what
        /// the member holds, in a fill and in a new object whose constructor or initializer gave it something.
        /// </para>
        /// </remarks>
        private void EmitMembers(ObjectPlan plan, Action loadOwner, bool existing = false)
        {
            Parts parts = new();
            CollectMembers(plan, parts, loadOwner, existing ? new Existing(plan.Target, null, loadOwner) : null, arrived: null);
            EmitParts(parts);
        }

        /// <summary>Whether a nested object is made when its first value turns up, and not up front.</summary>
        private bool OnDemand => !_source.AssignsDefaultWhenMissing;

        /// <summary>
        /// Adds a read to the parts. Inside an object that is left alone where a value has no conversion to its member, a value
        /// whose class is known only when it is read is looked at first: in a dictionary before anything is assigned, as an object that
        /// is there may be filled; from any other source as it is read.
        /// </summary>
        private void AddRead(Parts parts, ReadPlan read, Action emit)
        {
            if (_unfit is not { } unfit || read.Conversion.Kind != ConversionKind.Runtime)
            {
                parts.Reads.Add((read, _unfit is { } flag && _source is DictionarySource ? () => EmitUnless(flag, emit) : emit));
                return;
            }

            if (_source is DictionarySource)
            {
                parts.Checks.Add(() =>
                {
                    Label skip = _il.DefineLabel();
                    EmitCurrent(read);
                    read.Value.EmitProbe(_context, skip);
                    _fitting = unfit;
                    EmitLook(read, skip);
                    _fitting = _looked = null;
                    _il.MarkLabel(skip);
                });

                parts.Reads.Add((read, () => EmitUnless(unfit, emit)));
                return;
            }

            parts.Reads.Add((read, () =>
            {
                _fitting = unfit;
                emit();
                _fitting = null;
            }));
        }

        /// <summary>if (!flag) { ... }</summary>
        private void EmitUnless(LocalBuilder flag, Action emit)
        {
            Label end = _il.DefineLabel();
            _il.Emit(OpCodes.Ldloc, flag);
            _il.Emit(OpCodes.Brtrue, end);
            emit();
            _il.MarkLabel(end);
        }

        /// <summary>
        /// if (!Conversions.Fits(value)) { unfit = true; goto skip; } for a value that is looked at when it is read. Follows the value's probe.
        /// </summary>
        private void EmitLook(ReadPlan read, Label skip)
        {
            if (_fitting is not { } unfit)
            {
                return;
            }

            LocalBuilder value = _il.DeclareLocal(typeof(object));
            Label fits = _il.DefineLabel();

            if (read.Boxed)
            {
                read.Value.EmitLoadBoxed(_context);
            }
            else
            {
                read.Value.EmitLoad(_context);
                EmitBoxIfNeeded(read.Value.Type, typeof(object));
            }

            _il.Emit(OpCodes.Stloc, value);
            EmitBranchUnless(value, skip);
            _il.Emit(OpCodes.Ldloc, value);
            _il.Emit(OpCodes.Call, typeof(Conversions).GetMethod(nameof(Conversions.Fits))!.MakeGenericMethod(read.To));
            _il.Emit(OpCodes.Brtrue, fits);
            EmitSet(unfit);
            _il.Emit(OpCodes.Br, skip);
            _il.MarkLabel(fits);
            _looked = value;
        }

        /// <summary>Whether a value the object or one inside it takes is of a class known only when it is read.</summary>
        private static bool HasRuntimeReads(ObjectPlan plan)
            => plan.Arguments.Concat(plan.Members.Select(member => member.Value)).Any(value
                => value is ReadPlan { Conversion.Kind: ConversionKind.Runtime } || (value is BuildPlan build && HasRuntimeReads(build.Object)));

        private void EmitParts(Parts parts)
        {
            foreach (Action check in parts.Checks)
            {
                check();
            }

            foreach ((_, Action emit) in InOrder(parts.Reads, part => part.Read))
            {
                emit();
            }

            // Innermost first: putting a nested object in place may be what creates the one around it.
            foreach (Action place in Enumerable.Reverse(parts.Placings))
            {
                place();
            }
        }

        /// <summary>The members of an object that is made before they are assigned.</summary>
        /// <param name="plan">The object.</param>
        /// <param name="parts">Takes the reads and the nested objects.</param>
        /// <param name="load">Pushes the object, or the address of the struct, to assign on.</param>
        /// <param name="existing">The object where it is one that is being filled; null for a new one.</param>
        /// <param name="arrived">As the one of a <see cref="Place"/>.</param>
        private void CollectMembers(ObjectPlan plan, Parts parts, Action load, Existing? existing, Action? arrived)
        {
            foreach (MemberPlan member in plan.Members)
            {
                Collect(member.Value, parts, new Place(load, () => EmitStore(member.Member, plan.Target), member.Member.Type, plan.Target, arrived), existing, member.Member.Member);
            }
        }

        /// <summary>One value: a read of its own, or an object that is put together.</summary>
        /// <param name="value">The value.</param>
        /// <param name="parts">Takes the reads and the nested objects.</param>
        /// <param name="place">Where the value goes.</param>
        /// <param name="owner">What the value's owner is when it is being filled; null when it is new.</param>
        /// <param name="member">The member of the owner that holds the value; null where none is known to.</param>
        private void Collect(ValuePlan value, Parts parts, Place place, Existing? owner, MemberInfo? member)
        {
            if (value is not BuildPlan { Object: var obj })
            {
                ReadPlan read = (ReadPlan)value;
                AddRead(parts, read, () =>
                {
                    if (place.Arrived == null)
                    {
                        EmitAssign(read, place.Load, place.Store, place.Type, keepWhenMissing: OnDemand);
                    }
                    else
                    {
                        EmitAssignNoted(read, place, place.Arrived);
                    }
                });

                return;
            }

            LocalBuilder? around = _unfit;

            if (obj.Lenient && HasRuntimeReads(obj))
            {
                _unfit = _il.DeclareLocal(typeof(bool));
            }

            int placing = parts.Placings.Count;

            if (obj.Arguments.Length > 0)
            {
                CollectConstructed(obj, parts, place, owner, member);
            }
            else if (obj.Target.IsValueType)
            {
                CollectStruct(obj, parts, place, owner, member);
            }
            else
            {
                CollectClass(obj, parts, place, owner, member);
            }

            if (_unfit is { } unfit)
            {
                // The first placing that was added is the one of the object itself.
                Action put = parts.Placings[placing];
                parts.Placings[placing] = () => EmitUnless(unfit, put);
            }

            _unfit = around;
        }

        /// <summary>A class with a parameterless constructor: null until it is made.</summary>
        private void CollectClass(ObjectPlan plan, Parts parts, Place place, Existing? owner, MemberInfo? member)
        {
            LocalBuilder local = _il.DeclareLocal(plan.Target);
            ConstructorInfo constructor = plan.Constructor!;

            parts.Placings.Add(() =>
            {
                Label none = _il.DefineLabel();

                if (OnDemand)
                {
                    _il.Emit(OpCodes.Ldloc, local);
                    _il.Emit(OpCodes.Brfalse, none);
                }

                place.Load();
                _il.Emit(OpCodes.Ldloc, local);
                place.Store();
                _il.MarkLabel(none);
            });

            if (OnDemand)
            {
                EmitTakeExisting(owner, member, local, null);

                // if (local == null) local = new(); then the local.
                CollectMembers(plan, parts, () =>
                {
                    Label exists = _il.DefineLabel();
                    _il.Emit(OpCodes.Ldloc, local);
                    _il.Emit(OpCodes.Brtrue, exists);
                    _il.Emit(OpCodes.Newobj, constructor);
                    _il.Emit(OpCodes.Stloc, local);
                    _il.MarkLabel(exists);
                    _il.Emit(OpCodes.Ldloc, local);
                }, owner == null ? null : new Existing(plan.Target, none => EmitBranchUnless(local, none), () => _il.Emit(OpCodes.Ldloc, local)), arrived: null);
            }
            else
            {
                _il.Emit(OpCodes.Newobj, constructor);
                _il.Emit(OpCodes.Stloc, local);
                CollectMembers(plan, parts, () => _il.Emit(OpCodes.Ldloc, local), null, place.Arrived);
            }
        }

        /// <summary>
        /// A struct whose members are assigned: a local that starts from what the member holds, else zero-initialised
        /// or made by the struct's own parameterless constructor, and put in its place when a value has turned up.
        /// </summary>
        private void CollectStruct(ObjectPlan plan, Parts parts, Place place, Existing? owner, MemberInfo? member)
        {
            LocalBuilder local = _il.DeclareLocal(plan.Target);
            LocalBuilder there = _il.DeclareLocal(typeof(bool));
            LocalBuilder? held = owner == null && plan.Constructor == null ? null : _il.DeclareLocal(typeof(bool));

            void Start()
            {
                Label started = _il.DefineLabel();

                if (owner != null)
                {
                    _il.Emit(OpCodes.Ldloc, held!);
                    _il.Emit(OpCodes.Brtrue, started);
                }

                EmitTakeMade(place, member, local, plan.Constructor == null ? null : held);

                if (plan.Constructor != null)
                {
                    _il.Emit(OpCodes.Ldloc, held!);
                    _il.Emit(OpCodes.Brtrue, started);
                    _il.Emit(OpCodes.Newobj, plan.Constructor);
                    _il.Emit(OpCodes.Stloc, local);
                }

                _il.MarkLabel(started);
            }

            parts.Placings.Add(() => EmitPlace(place, local, there));
            EmitTakeExisting(owner, member, local, held);
            Existing? existing = owner == null ? null : Holding(plan.Target, local, held!);

            if (!OnDemand)
            {
                Start();
                CollectMembers(plan, parts, () => _il.Emit(OpCodes.Ldloca, local), existing, () => EmitSet(there));
                return;
            }

            CollectMembers(plan, parts, () =>
            {
                // if (!there) { start; there = true; }
                Label begun = _il.DefineLabel();
                _il.Emit(OpCodes.Ldloc, there);
                _il.Emit(OpCodes.Brtrue, begun);
                Start();
                EmitSet(there);
                _il.MarkLabel(begun);
                _il.Emit(OpCodes.Ldloca, local);
            }, existing, arrived: null);
        }

        /// <summary>
        /// An object that a constructor with parameters makes: its values wait in locals, and it is made when
        /// all of them are read, if one has turned up. What the source does not have is taken from the object
        /// that is there: in a fill the one the member holds, and in a new object the struct it was made with.
        /// </summary>
        private void CollectConstructed(ObjectPlan plan, Parts parts, Place place, Existing? owner, MemberInfo? member)
        {
            LocalBuilder local = _il.DeclareLocal(plan.Target);
            LocalBuilder there = _il.DeclareLocal(typeof(bool));

            // A class is made anew where nothing is filled, whatever the new object was made with.
            bool made = plan.Target.IsValueType && place.Owner != null && CanRead(member);
            LocalBuilder? held = owner == null && !made ? null : _il.DeclareLocal(typeof(bool));
            Existing? existing = held == null ? null : Holding(plan.Target, local, held);
            List<(MemberInfo? Holder, LocalBuilder Value, LocalBuilder Has)> waiting = [];
            List<(TargetMember Member, LocalBuilder Value, LocalBuilder Has)> members = [];
            LocalBuilder[] arguments = null!;
            LocalBuilder[] given = [.. plan.Arguments.Select(_ => _il.DeclareLocal(typeof(bool)))];

            void Arrived() => EmitSet(there);

            parts.Placings.Add(() =>
            {
                Label none = _il.DefineLabel();
                EmitBranchUnless(there, none);

                if (made)
                {
                    Label taken = _il.DefineLabel();

                    if (owner != null)
                    {
                        _il.Emit(OpCodes.Ldloc, held!);
                        _il.Emit(OpCodes.Brtrue, taken);
                    }

                    EmitTakeMade(place, member, local, held);
                    _il.MarkLabel(taken);
                }

                if (existing != null)
                {
                    foreach ((MemberInfo? holder, LocalBuilder value, LocalBuilder has) in waiting)
                    {
                        EmitTakeWaiting(existing, holder, value, has);
                    }
                }

                EmitNote($"The {plan.Target.Name} could not be constructed");
                LocalBuilder refused = _il.DeclareLocal(typeof(bool));
                _il.BeginExceptionBlock();

                foreach (LocalBuilder argument in arguments)
                {
                    _il.Emit(OpCodes.Ldloc, argument);
                }

                _il.Emit(OpCodes.Newobj, plan.Constructor!);
                _il.Emit(OpCodes.Stloc, local);

                // The constructor does not take what is passed for a value that is missing, null or an empty text: the place is
                // left alone. What it does not take where every value is there is an error.
                _il.BeginCatchBlock(typeof(Exception));
                _il.Emit(OpCodes.Pop);
                Label lacking = _il.DefineLabel();

                for (int i = 0; i < arguments.Length; i++)
                {
                    EmitBranchUnless(given[i], lacking);

                    if (!arguments[i].LocalType.IsValueType)
                    {
                        EmitBranchUnless(arguments[i], lacking);
                    }

                    if (arguments[i].LocalType == typeof(string))
                    {
                        _il.Emit(OpCodes.Ldloc, arguments[i]);
                        _il.Emit(OpCodes.Call, typeof(string).GetMethod(nameof(string.IsNullOrEmpty))!);
                        _il.Emit(OpCodes.Brtrue, lacking);
                    }
                }

                _il.Emit(OpCodes.Rethrow);
                _il.MarkLabel(lacking);
                EmitSet(refused);
                _il.EndExceptionBlock();
                _il.Emit(OpCodes.Ldloc, refused);
                _il.Emit(OpCodes.Brtrue, none);

                foreach ((TargetMember target, LocalBuilder value, LocalBuilder has) in members)
                {
                    Label missing = _il.DefineLabel();
                    EmitBranchUnless(has, missing);
                    _il.Emit(plan.Target.IsValueType ? OpCodes.Ldloca : OpCodes.Ldloc, local);
                    _il.Emit(OpCodes.Ldloc, value);
                    EmitStore(target, plan.Target);
                    _il.MarkLabel(missing);
                }

                EmitPlace(place, local, null);
                _il.MarkLabel(none);
            });

            EmitTakeExisting(owner, member, local, held);
            arguments = CollectArguments(plan, parts, Arrived, owner == null ? null : existing, existing == null ? null : waiting, given);

            // What a new object is given, and where there is one already also what that one has.
            foreach ((TargetMember target, ValuePlan? value) in MembersOf(plan, whole: existing != null))
            {
                LocalBuilder slot = _il.DeclareLocal(target.Type);
                LocalBuilder has = _il.DeclareLocal(typeof(bool));
                members.Add((target, slot, has));
                waiting.Add((target.Member, slot, has));

                if (value != null)
                {
                    Collect(value, parts, Waiting(() =>
                    {
                        _il.Emit(OpCodes.Stloc, slot);
                        EmitSet(has);
                    }, target.Type, Arrived), owner == null ? null : existing, target.Member);
                }
            }
        }

        /// <summary>The members of <paramref name="plan"/> with their values; with <paramref name="whole"/> also those without one that its constructor does not set.</summary>
        private static List<(TargetMember Member, ValuePlan? Value)> MembersOf(ObjectPlan plan, bool whole)
        {
            List<(TargetMember, ValuePlan?)> members = [.. plan.Members.Select(member => (member.Member, (ValuePlan?)member.Value))];

            if (whole)
            {
                HashSet<string> named = new(
                    plan.Members.Select(member => member.Member.Name).Concat(plan.Constructor!.GetParameters().Select(parameter => parameter.Name!)),
                    StringComparer.OrdinalIgnoreCase);

                members.AddRange(TargetBinding.Members(plan.Target).Where(member => !named.Contains(member.Name)).Select(member => (member, (ValuePlan?)null)));
            }

            return members;
        }

        /// <summary>
        /// The locals a constructor's arguments are read into, each holding what is passed when the source has no
        /// value for it.
        /// </summary>
        /// <param name="plan">The object that is constructed.</param>
        /// <param name="parts">Takes the reads and the nested objects.</param>
        /// <param name="arrived">Notes that a value has turned up; null where nothing asks.</param>
        /// <param name="existing">The object the new one replaces in a fill, for the objects inside it; null for none.</param>
        /// <param name="waiting">
        /// Takes each argument with the member that holds it in an object that is there already, and whether the source gave it; null where nothing asks.
        /// </param>
        /// <param name="given">Per argument the flag that says that a value which is no null has turned up for it; null where nothing asks.</param>
        private LocalBuilder[] CollectArguments(
            ObjectPlan plan, Parts parts, Action? arrived, Existing? existing, List<(MemberInfo? Holder, LocalBuilder Value, LocalBuilder Has)>? waiting, LocalBuilder[]? given = null)
        {
            ParameterInfo[] parameters = plan.Constructor!.GetParameters();
            LocalBuilder[] arguments = new LocalBuilder[parameters.Length];

            for (int i = 0; i < parameters.Length; i++)
            {
                LocalBuilder local = arguments[i] = _il.DeclareLocal(parameters[i].ParameterType);
                MemberInfo? member = waiting == null ? null : HolderOf(parameters[i], plan.Target);
                LocalBuilder? has = waiting == null ? null : _il.DeclareLocal(typeof(bool));
                waiting?.Add((member, local, has!));
                Action? note = arrived;

                if (given != null)
                {
                    LocalBuilder there = given[i];

                    note = () =>
                    {
                        arrived?.Invoke();
                        EmitSet(there);
                    };
                }

                switch (plan.Arguments[i])
                {
                    case ReadPlan read:
                        // What the parameter declares stays when the source has no value for it in this item.
                        if (TargetBinding.DeclaredDefault(parameters[i]) is { } declared)
                        {
                            _context.EmitConstant(declared, parameters[i].ParameterType);
                            _il.Emit(OpCodes.Stloc, local);
                        }

                        AddRead(parts, read, () => EmitArgument(read, local, has, note));
                        break;

                    case ConstantPlan constant:
                        _context.EmitConstant(constant.Value, constant.Type);
                        _il.Emit(OpCodes.Stloc, local);
                        break;

                    case BuildPlan build:
                        Collect(build, parts, Waiting(() =>
                        {
                            _il.Emit(OpCodes.Stloc, local);

                            if (has != null)
                            {
                                EmitSet(has);
                            }
                        }, parameters[i].ParameterType, note), existing, member);
                        break;
                }
            }

            return arguments;
        }

        /// <summary>local = value; where there is one, with <paramref name="has"/> and <paramref name="arrived"/> to say so.</summary>
        private void EmitArgument(ReadPlan read, LocalBuilder local, LocalBuilder? has, Action? arrived)
        {
            Label skip = _il.DefineLabel();
            EmitToLocal(read, local, skip);

            if (arrived != null)
            {
                if (OnDemand)
                {
                    arrived();
                }
                else
                {
                    EmitUnlessNull(local, arrived);
                }
            }

            if (has == null)
            {
                _il.MarkLabel(skip);
            }
            else if (OnDemand)
            {
                EmitSet(has);
                _il.MarkLabel(skip);
            }
            else
            {
                // What is missing in an object is a value too: the object that is there does not say what it is.
                _il.MarkLabel(skip);
                EmitSet(has);
            }
        }

        /// <summary>A place that is a local, for a value a constructor or what follows it takes later.</summary>
        private Place Waiting(Action store, Type type, Action? arrived)
            => OnDemand ? new Place(() => arrived?.Invoke(), store, type) : new Place(static () => { }, store, type, Arrived: arrived);

        /// <summary>if (!has &amp;&amp; existing is there) { value = existing.Member; has = true; }</summary>
        private void EmitTakeWaiting(Existing existing, MemberInfo? holder, LocalBuilder value, LocalBuilder has)
        {
            if (!CanRead(holder))
            {
                return;
            }

            Label done = _il.DefineLabel();
            _il.Emit(OpCodes.Ldloc, has);
            _il.Emit(OpCodes.Brtrue, done);
            existing.Test!(done);

            // What the object that is there holds counts as it is, null too.
            EmitTakeExisting(existing, holder, value, null);
            EmitSet(has);
            _il.MarkLabel(done);
        }

        /// <summary>
        /// place = value, for a source whose missing values are assigned too: also the default when there is
        /// none, with <paramref name="arrived"/> only where there is a value that is no null.
        /// </summary>
        private void EmitAssignNoted(ReadPlan read, Place place, Action arrived)
        {
            Label skip = _il.DefineLabel();
            LocalBuilder value = _il.DeclareLocal(place.Type);
            EmitToLocal(read, value, skip);
            EmitUnlessNull(value, arrived);
            _il.MarkLabel(skip);
            place.Load();
            _il.Emit(OpCodes.Ldloc, value);
            place.Store();
        }

        /// <summary>if (value != null) note; and always for a type that holds no null.</summary>
        private void EmitUnlessNull(LocalBuilder value, Action note)
        {
            Label none = _il.DefineLabel();

            if (Nullable.GetUnderlyingType(value.LocalType) != null)
            {
                _il.Emit(OpCodes.Ldloca, value);
                _il.Emit(OpCodes.Call, value.LocalType.GetProperty(nameof(Nullable<int>.HasValue))!.GetMethod!);
                _il.Emit(OpCodes.Brfalse, none);
            }
            else if (!value.LocalType.IsValueType)
            {
                EmitBranchUnless(value, none);
            }

            note();
            _il.MarkLabel(none);
        }

        /// <summary>
        /// local = owner.Member, for a struct in a new object: what the object's constructor or an initializer gave it.
        /// </summary>
        /// <param name="place">Where the struct goes; its owner is what the place pushes.</param>
        /// <param name="member">The member that holds the struct; null where none does.</param>
        /// <param name="local">Takes the struct.</param>
        /// <param name="held">
        /// Set when it was given something: a struct that is all zeros is one that nothing was given. Null where nothing asks.
        /// </param>
        private void EmitTakeMade(Place place, MemberInfo? member, LocalBuilder local, LocalBuilder? held)
        {
            if (place.Owner == null || !CanRead(member))
            {
                return;
            }

            EmitTakeExisting(new Existing(place.Owner, null, place.Load), member, local, held);

            if (held == null)
            {
                return;
            }

            Label given = _il.DefineLabel();
            EmitBranchIfGiven(local.LocalType, () => _il.Emit(OpCodes.Ldloca, local), given);
            _il.Emit(OpCodes.Ldc_I4_0);
            _il.Emit(OpCodes.Stloc, held);
            _il.MarkLabel(given);
        }

        /// <summary>Branches to <paramref name="given"/> when a field of the struct, or of a struct inside it, is not zero.</summary>
        private void EmitBranchIfGiven(Type type, Action loadAddress, Label given)
        {
            foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                Type held = Conversions.StackType(field.FieldType);

                if (held.IsValueType && !held.IsPrimitive)
                {
                    EmitBranchIfGiven(held, () =>
                    {
                        loadAddress();
                        _il.Emit(OpCodes.Ldflda, field);
                    }, given);
                    continue;
                }

                loadAddress();
                _il.Emit(OpCodes.Ldfld, field);

                if (held == typeof(double) || held == typeof(float))
                {
                    _il.Emit(OpCodes.Conv_R8);
                    _il.Emit(OpCodes.Ldc_R8, 0.0);
                    _il.Emit(OpCodes.Bne_Un, given);
                }
                else
                {
                    _il.Emit(OpCodes.Brtrue, given);
                }
            }
        }

        /// <summary>The readable member that holds what <paramref name="parameter"/> was given: the one of its name and type; null for none.</summary>
        private static MemberInfo? HolderOf(ParameterInfo parameter, Type type)
            => SourceBinding.Readable(type).Find(member
                => string.Equals(member.Name, parameter.Name, StringComparison.OrdinalIgnoreCase) && SourceBinding.TypeOf(member) == parameter.ParameterType);

        private static bool CanRead(MemberInfo? member) => member is FieldInfo || (member as PropertyInfo)?.GetGetMethod(nonPublic: true) != null;

        /// <summary>An object in a local that is there when a flag says so.</summary>
        private Existing Holding(Type type, LocalBuilder local, LocalBuilder held)
            => new(type, none => EmitBranchUnless(held, none), () => _il.Emit(type.IsValueType ? OpCodes.Ldloca : OpCodes.Ldloc, local));

        /// <summary>if (flag) place = local; with a struct made nullable where the place wants it so. Without a flag, always.</summary>
        private void EmitPlace(Place place, LocalBuilder local, LocalBuilder? flag)
        {
            Label none = _il.DefineLabel();

            if (flag != null)
            {
                EmitBranchUnless(flag, none);
            }

            place.Load();
            _il.Emit(OpCodes.Ldloc, local);

            if (Nullable.GetUnderlyingType(place.Type) is Type underlying)
            {
                _il.Emit(OpCodes.Newobj, place.Type.GetConstructor([underlying])!);
            }

            place.Store();
            place.Arrived?.Invoke();
            _il.MarkLabel(none);
        }

        /// <summary>flag = true;</summary>
        private void EmitSet(LocalBuilder flag)
        {
            _il.Emit(OpCodes.Ldc_I4_1);
            _il.Emit(OpCodes.Stloc, flag);
        }

        private void EmitBranchUnless(LocalBuilder condition, Label target)
        {
            _il.Emit(OpCodes.Ldloc, condition);
            _il.Emit(OpCodes.Brfalse, target);
        }

        /// <summary>
        /// local = owner.Member, where the owner is there and the member can
        /// be read: what an object being filled already holds.
        /// </summary>
        /// <param name="owner">The object being filled; null when nothing is.</param>
        /// <param name="member">The member that holds the value; null where none does.</param>
        /// <param name="local">Takes the value; of a nullable struct, the value it has.</param>
        /// <param name="held">Set when the value was taken and is no null; null where nothing asks.</param>
        private void EmitTakeExisting(Existing? owner, MemberInfo? member, LocalBuilder local, LocalBuilder? held)
        {
            if (owner == null || !CanRead(member))
            {
                return;
            }

            Label none = _il.DefineLabel();
            owner.Test?.Invoke(none);
            owner.Load();

            if (member is FieldInfo field)
            {
                _il.Emit(OpCodes.Ldfld, field);
            }
            else
            {
                _il.Emit(owner.Type.IsValueType ? OpCodes.Call : OpCodes.Callvirt, ((PropertyInfo)member!).GetGetMethod(nonPublic: true)!);
            }

            Type type = SourceBinding.TypeOf(member!);

            if (type != local.LocalType)
            {
                // A nullable struct: what it holds, if it holds something.
                LocalBuilder nullable = _il.DeclareLocal(type);
                _il.Emit(OpCodes.Stloc, nullable);
                _il.Emit(OpCodes.Ldloca, nullable);
                _il.Emit(OpCodes.Call, type.GetProperty(nameof(Nullable<int>.HasValue))!.GetMethod!);
                _il.Emit(OpCodes.Brfalse, none);
                _il.Emit(OpCodes.Ldloca, nullable);
                _il.Emit(OpCodes.Call, type.GetMethod(nameof(Nullable<int>.GetValueOrDefault), Type.EmptyTypes)!);
            }

            _il.Emit(OpCodes.Stloc, local);

            if (held != null)
            {
                if (type.IsValueType)
                {
                    EmitSet(held);
                }
                else
                {
                    // held = local != null;
                    _il.Emit(OpCodes.Ldloc, local);
                    _il.Emit(OpCodes.Ldnull);
                    _il.Emit(OpCodes.Cgt_Un);
                    _il.Emit(OpCodes.Stloc, held);
                }
            }

            _il.MarkLabel(none);
        }
    }
}
