using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>
/// A <see cref="ReaderSource"/> as the engine reads it, for one compilation: every member has a value
/// that stands for the local its value is read into, and the loop that reads them is emitted before the
/// body that builds the object (<see cref="EmitReads"/>).
/// </summary>
/// <remarks>
/// The planner decides what an object is built from as for any source; the source cannot know what an
/// item holds, so it has a value for every name, and whether the value was there is known when the
/// method runs.
/// </remarks>
/// <param name="owner">The caller's source.</param>
/// <param name="scope">The target types whose methods are being compiled, from the outermost to this one.</param>
internal sealed class ReaderMapSource(ReaderSource owner, CompileScope scope) : MapSource
{
    private static readonly MethodInfo Reporter = typeof(UserReports).GetMethod(nameof(UserReports.Report))!;
    private static readonly MethodInfo GetTypeFromHandle = typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!;

    public ReaderSource Owner => owner;

    public CompileScope Scope => scope;

    public override string Description => owner.Description;

    public override SourceValue? Find(IEnumerable<string> names) => new ReaderMember(this, [.. names.Distinct()], null);

    public override bool IsSingle(Type target) => owner.IsSingle(target);

    public override SourceValue Single(Type target) => new ReaderRoot(this);

    public override bool HasPrefixedValues => false;

    public override bool NamesMembers => owner.NamesMembers;

    public override string[] NamesOf(MemberInfo member, string[] names) => owner.MemberNames(member, names);

    public override bool TestsNull => true;

    public override void EmitIsNull(EmitContext context)
        => DelegateCall.Emit(context, owner.NullCall, () => context.IL.Emit(OpCodes.Ldarg_1));

    public override bool RefusesItems => true;

    public override void EmitRefusal(EmitContext context)
        => DelegateCall.Emit(context, owner.MembersBegin, () => context.IL.Emit(OpCodes.Ldarg_1));

    public override MethodInfo? FailureReporter => Reporter;

    public override object? ReporterState => owner;

    public override bool ReadsAhead => true;

    /// <summary>
    /// The loop that reads the members that arrive, into a local for each value of the plan, in the order
    /// they arrive. In C# terms, for members <c>Id</c> (names "id", "Id") and <c>Name</c>:
    /// <code>
    /// previous = -1;
    /// while ((entry = next(ref reader, names, previous)) >= 0)
    /// {
    ///     previous = entry;
    ///     switch (entry)
    ///     {
    ///         case 0:                                  // "id": the best name of Id
    ///             if (isNull(ref reader)) continue;    // a null is a missing value
    ///             id = read(ref reader); idName = 1;
    ///             continue;
    ///         case 1:                                  // "Id": the second
    ///             if (isNull(ref reader)) continue;
    ///             if (idName != 0 &amp;&amp; idName - 1 &lt; 1) { skip(ref reader); continue; }   // "id" was read already
    ///             id = read(ref reader); idName = 2;
    ///             continue;
    ///         case 2: ...
    ///     }
    /// }
    /// </code>
    /// The body that is emitted after it reads each value from its local, and treats a local that was never
    /// set as a missing value.
    /// </summary>
    public override void EmitReads(EmitContext context, ObjectPlan plan, StepNotes notes)
    {
        ILGenerator il = context.IL;
        List<(ReadPlan Plan, ReaderMember Member)> reads = [];

        foreach (ValuePlan? argument in plan.Arguments)
        {
            if (argument is ReadPlan read)
            {
                reads.Add((read, MemberOf(read)));
            }
        }

        foreach (MemberPlan member in plan.Members)
        {
            if (member.Value is ReadPlan read)
            {
                reads.Add((read, MemberOf(read)));
            }
        }

        // Only what the plan reads has a name in the lookup. A name that two ask for is one entry, read once.
        List<string> names = [];
        List<List<(ReadPlan Plan, ReaderMember Member, int Rank)>> takers = [];
        Dictionary<string, int> index = [];

        foreach ((ReadPlan read, ReaderMember member) in reads)
        {
            member.Local = il.DeclareLocal(member.Type);

            // The place of the name the value was read under, one more than the name's number: zero is not read.
            if (member.Names.Length > 1 || member.Type.IsValueType)
            {
                member.Name = il.DeclareLocal(typeof(int));
            }

            for (int rank = 0; rank < member.Names.Length; rank++)
            {
                string name = member.Names[rank];

                if (!index.TryGetValue(name, out int entry))
                {
                    entry = names.Count;
                    index[name] = entry;
                    names.Add(name);
                    takers.Add([]);
                }
                else if (!takers[entry][0].Member.Read!.SameAs(member.Read!))
                {
                    throw new CannotReadException(
                        $"{plan.Target.Name} cannot be read from {owner.Description}: '{name}' is the name of both {takers[entry][0].Plan.Target} and {read.Target}, "
                        + "which are not read in the same way, and a value is read once.");
                }

                takers[entry].Add((read, member, rank));
            }
        }

        Type namesType = owner.MembersNext.GetType().GetMethod("Invoke")!.GetParameters()[1].ParameterType;
        object lookup = owner.NamesFor(names, namesType);
        LocalBuilder previous = il.DeclareLocal(typeof(int));
        LocalBuilder current = il.DeclareLocal(typeof(int));
        Label loop = il.DefineLabel();
        Label end = il.DefineLabel();
        Label[] cases = [.. names.Select(_ => il.DefineLabel())];
        Action atLoop = notes.Text($"{Routes.Name(plan.Target)} could not be read");

        il.Emit(OpCodes.Ldc_I4_M1);
        il.Emit(OpCodes.Stloc, previous);

        il.MarkLabel(loop);
        atLoop();

        DelegateCall.Emit(context, owner.MembersNext, () =>
        {
            il.Emit(OpCodes.Ldarg_1);
            context.EmitConstant(lookup, namesType);
            il.Emit(OpCodes.Ldloc, previous);
        });

        il.Emit(OpCodes.Stloc, current);
        il.Emit(OpCodes.Ldloc, current);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Blt, end);
        il.Emit(OpCodes.Ldloc, current);
        il.Emit(OpCodes.Stloc, previous);

        if (cases.Length > 0)
        {
            il.Emit(OpCodes.Ldloc, current);
            il.Emit(OpCodes.Switch, cases);
        }

        il.Emit(OpCodes.Br, loop);

        for (int entry = 0; entry < cases.Length; entry++)
        {
            il.MarkLabel(cases[entry]);
            EmitCase(context, takers[entry], notes, loop);
        }

        il.MarkLabel(end);
    }

    /// <summary>What is done with a member that arrives under a name: the value is read, or passed over.</summary>
    private void EmitCase(EmitContext context, List<(ReadPlan Plan, ReaderMember Member, int Rank)> takers, StepNotes notes, Label loop)
    {
        ILGenerator il = context.IL;

        // A null is a missing value, for every kind of member.
        DelegateCall.Emit(context, owner.NullCall, () => il.Emit(OpCodes.Ldarg_1));
        il.Emit(OpCodes.Brtrue, loop);

        if (takers.Count == 1)
        {
            (ReadPlan plan, ReaderMember member, int rank) = takers[0];

            if (Compares(member, rank))
            {
                EmitSkipIfBetterRead(context, member, rank, loop);
            }

            notes.Read(plan);
            member.Read!.Emit(context);
            il.Emit(OpCodes.Stloc, member.Local!);
            EmitRecord(il, member, rank);
            il.Emit(OpCodes.Br, loop);
            return;
        }

        // Two or more ask for the name: read once, and given to each that has not a better name already.
        Label read = il.DefineLabel();

        if (takers.TrueForAll(taker => Compares(taker.Member, taker.Rank)))
        {
            foreach ((_, ReaderMember member, int rank) in takers)
            {
                EmitBetter(il, member, rank);
                il.Emit(OpCodes.Brfalse, read);
            }

            DelegateCall.Emit(context, owner.SkipCall, () => il.Emit(OpCodes.Ldarg_1));
            il.Emit(OpCodes.Br, loop);
        }

        il.MarkLabel(read);
        notes.Read(takers[0].Plan);
        LocalBuilder once = il.DeclareLocal(takers[0].Member.Type);
        takers[0].Member.Read!.Emit(context);
        il.Emit(OpCodes.Stloc, once);

        foreach ((_, ReaderMember member, int rank) in takers)
        {
            Label next = il.DefineLabel();

            if (Compares(member, rank))
            {
                EmitBetter(il, member, rank);
                il.Emit(OpCodes.Brtrue, next);
            }

            il.Emit(OpCodes.Ldloc, once);
            il.Emit(OpCodes.Stloc, member.Local!);
            EmitRecord(il, member, rank);
            il.MarkLabel(next);
        }

        il.Emit(OpCodes.Br, loop);
    }

    /// <summary>Whether a value read under the name of this rank can find that a better name was read before it.</summary>
    private static bool Compares(ReaderMember member, int rank) => rank > 0 && member.Name != null;

    /// <summary>if (a better name was read) { skip(ref reader); continue; }</summary>
    private void EmitSkipIfBetterRead(EmitContext context, ReaderMember member, int rank, Label loop)
    {
        ILGenerator il = context.IL;
        Label take = il.DefineLabel();

        EmitBetter(il, member, rank);
        il.Emit(OpCodes.Brfalse, take);
        DelegateCall.Emit(context, owner.SkipCall, () => il.Emit(OpCodes.Ldarg_1));
        il.Emit(OpCodes.Br, loop);
        il.MarkLabel(take);
    }

    /// <summary>Pushes whether a name better than the one of this rank has been read: (uint)(name - 1) &lt; (uint)rank.</summary>
    private static void EmitBetter(ILGenerator il, ReaderMember member, int rank)
    {
        il.Emit(OpCodes.Ldloc, member.Name!);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Sub);
        il.Emit(OpCodes.Ldc_I4, rank);
        il.Emit(OpCodes.Clt_Un);
    }

    /// <summary>Notes under which name the value was read, where that is kept.</summary>
    private static void EmitRecord(ILGenerator il, ReaderMember member, int rank)
    {
        if (member.Name != null)
        {
            il.Emit(OpCodes.Ldc_I4, rank + 1);
            il.Emit(OpCodes.Stloc, member.Name);
        }
    }

    private static ReaderMember MemberOf(ReadPlan read)
        => read.Value as ReaderMember ?? throw new InvalidOperationException($"{read.Target} is not read from the reader.");

    /// <summary>The tokens of an object read as one value.</summary>
    internal static void LoadType(ILGenerator il, Type type)
    {
        il.Emit(OpCodes.Ldtoken, type);
        il.Emit(OpCodes.Call, GetTypeFromHandle);
    }
}

/// <summary>
/// The value of one member (or constructor parameter): the local the loop reads it into. Found by its names
/// before the engine knows its type; <see cref="As"/> fixes the read.
/// </summary>
internal sealed class ReaderMember(ReaderMapSource source, string[] names, ReaderRead? read) : SourceValue
{
    /// <summary>What the member is looked for under, best first.</summary>
    public string[] Names => names;

    public ReaderRead? Read => read;

    /// <summary>Where the loop reads the value to.</summary>
    public LocalBuilder? Local { get; set; }

    /// <summary>Where the loop notes which name the value was read under; null where nothing needs it.</summary>
    public LocalBuilder? Name { get; set; }

    public override Type Type => read?.Type ?? throw new InvalidOperationException($"No read has been chosen for '{names[0]}'.");

    public override string Description => source.Owner.DescribeValue(names[0]);

    public override bool CanBeNull => !Type.IsValueType || Nullable.GetUnderlyingType(Type) != null;

    public override bool HasProbe => true;

    public override SourceValue As(Type wanted) => new ReaderMember(source, names, source.Owner.ReadOf(wanted, source.Scope));

    /// <summary>A value that was never read, or is a null reference, is missing.</summary>
    public override void EmitProbe(EmitContext context, Label skip)
    {
        ILGenerator il = context.IL;
        il.Emit(OpCodes.Ldloc, Type.IsValueType ? Name! : Local!);
        il.Emit(OpCodes.Brfalse, skip);
    }

    public override void EmitLoad(EmitContext context) => context.IL.Emit(OpCodes.Ldloc, Local!);
}

/// <summary>The value of a reading that starts at the reader: what a single value or a collection is read as.</summary>
internal sealed class ReaderRoot(ReaderMapSource source) : SourceValue
{
    private readonly ReaderRead? _read;

    private ReaderRoot(ReaderMapSource source, ReaderRead read)
        : this(source) => _read = read;

    public override Type Type => _read?.Type ?? throw new InvalidOperationException("No read has been chosen.");

    public override string Description => source.Owner.DescribeValue(string.Empty);

    public override bool CanBeNull => false;

    public override SourceValue As(Type wanted) => new ReaderRoot(source, source.Owner.ReadOf(wanted, source.Scope));

    public override void EmitLoad(EmitContext context)
    {
        // A null is read as default before this is reached, where the type has one.
        _read!.Emit(context);
    }
}
