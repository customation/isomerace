using System.Reflection;

namespace IsomerAce;

/// <summary>
/// Decides what is written for a type, by the rules the target is documented
/// to follow, and makes it the plan the emitter writes down. The rules live
/// here once; the emitter only does what the plan says.
/// </summary>
/// <remarks>
/// A value is written by the first rule that applies: a put for exactly its
/// type; a registered conversion to a type there is a put for; an object, by
/// the class it turns out to have; a dictionary; a sequence; a single value,
/// by the first put that takes it without loss; one that has members and is one value all the same
/// (<see cref="TextTypes.IsWhole"/>), by the first put that takes it or its text; anything else is an object.
/// An object that has no scope of its own to be written in (the target has no
/// <c>Nested</c>) is written in the place of the member that holds it, up to
/// <see cref="MaxDepth"/> objects deep.
/// </remarks>
internal sealed class WritePlanner<TWriter, TName>(WriteTable<TWriter, TName> table, WriteScope scope)
{
    /// <summary>How many objects deep a flattened object may reach, the one that is written included.</summary>
    private const int MaxDepth = 4;

    /// <summary>How a value is written, before it is made a plan.</summary>
    private enum Way
    {
        Put,
        Runtime,
        Dictionary,
        Collection,
        Object,
    }

    private TargetWrites<TWriter, TName> Writes => table.Writes;

    /// <summary>The plan for an item of <paramref name="type"/>, written under a name or not.</summary>
    public WritePlan Plan(Type type, bool named)
    {
        Type core = Nullable.GetUnderlyingType(type) ?? type;
        SelfValue self = new(type);

        // An item written through a source that is not registered is read by that source, whatever its type is.
        (Way way, PutFunction? put) = table.IsOwn(core) ? (Way.Object, null) : Classify(core, named, self.Description);

        // What a kind holds is only known from the item: it can be an element, not a named value.
        bool kind = way == Way.Object && !table.IsSource(core) && WriteKinds.IsKind(core);

        if (named && (kind || (way is Way.Object or Way.Dictionary && Writes.Nested == null) || (way == Way.Collection && Writes.Collection == null)))
        {
            // Nothing to write it in: a method that is called under a name and writes nothing.
            return new ValueWrite(type, true, new ObjectSource(type), new WriteValue(core.Name, null, self, new LeftOutHow(core.Name)));
        }

        if (core == type)
        {
            switch (way)
            {
                case Way.Object:
                    return PlanObject(type, named);

                case Way.Collection:
                    return PlanCollection(type, named);

                case Way.Dictionary:
                    return PlanDictionary(type, named);
            }
        }

        MapSource source = new ObjectSource(type);
        WriteHow how = How(source, self, core, way, put, named, core.Name, 0, string.Empty, type);

        return new ValueWrite(type, named, source, new WriteValue(core.Name, null, self, how))
        {
            NullValue = named ? Writes.PutNull : Writes.PutNullElement,
        };
    }

    private ObjectWrite PlanObject(Type type, bool named)
    {
        MapSource source = table.SourceFor(type);

        if (source.Named is not { } values)
        {
            throw new InvalidOperationException(
                $"{source.Description} are not known before an item is read, so {table.Target.GetType().Name} cannot write them. "
                + "Give the source its Names.");
        }

        WriteValue[] written = Values(source, values, string.Empty, 1, type, type);
        RefuseRepeatedNames(type, written);

        return new ObjectWrite(type, named, source, written)
        {
            Begin = named ? Writes.Nested?.Begin : Writes.Item?.Begin,
            End = named ? Writes.Nested?.End : Writes.Item?.End,
            NullItem = Writes.PutNullElement,
            NullValue = Writes.PutNull,
            NullMember = Writes.NullMembers ? Writes.PutNull : null,
        };
    }

    /// <summary>
    /// Refuses an object with a member written in the place of its object under the name of another member:
    /// <c>Address.City</c> beside <c>AddressCity</c>. Names a source has twice itself, as a reader can, are its own.
    /// </summary>
    private void RefuseRepeatedNames(Type type, WriteValue[] values)
    {
        if (table.Target.RepeatedNames is not { } advice || !Array.Exists(values, value => value.How is FlatHow))
        {
            return;
        }

        IEqualityComparer<TName> same = table.Target.SameName;

        // Those of the item itself are no fault among themselves.
        List<WriteValue> known = [.. values.Where(value => value.How is not (FlatHow or LeftOutHow))];

        foreach (WriteValue value in values.SelectMany(value => value.How is FlatHow flat ? flat.Leaves : []))
        {
            if (value.Name is TName name && known.Find(other => other.Name is TName taken && same.Equals(taken, name)) is { } other)
            {
                throw new InvalidOperationException(
                    $"{type.Name} cannot be written by {table.Target.GetType().Name}: {other.Value.Description} and {value.Value.Description} "
                    + $"are both written as '{value.Text}', and one of them would be lost. {advice}");
            }

            known.Add(value);
        }
    }

    private CollectionWrite PlanCollection(Type type, bool named)
    {
        Type element = CollectionMaps.ElementType(type) ?? typeof(object);
        Around? around = named ? Writes.Collection : Writes.Items;

        return new CollectionWrite(type, named, new ObjectSource(type), element, table.Method(element, false, scope))
        {
            Begin = around?.Begin,
            End = around?.End,
            NullItem = Writes.PutNullElement,
            NullValue = Writes.PutNull,
        };
    }

    private DictionaryWrite PlanDictionary(Type type, bool named)
    {
        (Type key, Type value) = DictionarySource.Lookup(type) is { } lookup
            ? (typeof(string), lookup.GetParameters()[1].ParameterType.GetElementType()!)
            : KeyTexts.Of(type)!.Value;
        Around? around = named ? Writes.Nested : Writes.Item;

        return new DictionaryWrite(type, named, new ObjectSource(type), key, value, table.Method(value, true, scope))
        {
            IsConverted = key != typeof(string) && PutOf(key) is not { } && Writes.Converted(key, named: true) != null,
            Begin = around?.Begin,
            End = around?.End,
            NullItem = Writes.PutNullElement,
            NullValue = Writes.PutNull,
        };
    }

    /// <summary>The put for a key as a value: the one for exactly its type, else what an open one gives.</summary>
    private PutFunction? PutOf(Type key) => Writes.Exact(key, named: true) ?? Writes.Open(key, named: true);

    /// <summary>
    /// Whether keys of a type that has a text are names, as the caller has said nothing else about them: a target of the caller's
    /// that has a put of its own for the type writes such a key as a value, and so is one that the caller converts to something else than text.
    /// </summary>
    private bool AreNames(Type key)
        => PutOf(key) is { } put
            ? put.Function.Method.Module == typeof(KeyTexts).Module
            : Writes.Converted(key, named: true) is not { } converted || converted.Type == typeof(string);

    /// <summary>How each of <paramref name="values"/> is written, as a member of an object of <paramref name="owner"/>.</summary>
    /// <param name="source">The source the values are of.</param>
    /// <param name="values">The values and their names.</param>
    /// <param name="prefix">What the names of an object that is written in the place of a member start with.</param>
    /// <param name="depth">How many objects deep the one whose values these are is.</param>
    /// <param name="owner">The type of the object the values belong to.</param>
    /// <param name="item">The type of the item that is written.</param>
    private WriteValue[] Values(
        MapSource source, IReadOnlyList<(string Name, SourceValue Value)> values, string prefix, int depth, Type owner, Type item)
    {
        List<WriteValue> written = [];

        foreach ((string name, SourceValue value) in values)
        {
            // A member the target leaves out on purpose is neither written nor listed as unwritten; an object left out is all of it.
            MemberInfo? member = value.Member;

            if (member != null && !table.Target.IsWritten(member))
            {
                continue;
            }

            string text = prefix + name;
            Type core = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
            (Way way, PutFunction? put) = Classify(core, true, value.Description, member: true);
            string label = source is ObjectSource ? $"{owner.Name}.{name}" : name;
            WriteHow how = How(source, value, core, way, put, true, label, depth, text, item);

            // A value that is left out, or written in the place of its members, has no name of its own.
            object? key = how is LeftOutHow or FlatHow ? null
                : member != null ? table.Target.MemberName(member, text)
                : table.Target.DerivedName(text);
            written.Add(new WriteValue(text, key, value, how));
        }

        return [.. written];
    }

    /// <param name="source">The source the value is of.</param>
    /// <param name="value">The value.</param>
    /// <param name="core">Its type, a nullable wrapper removed.</param>
    /// <param name="way">The rule that applies to it.</param>
    /// <param name="put">The put, for a single value.</param>
    /// <param name="named">Whether it is written under a name.</param>
    /// <param name="label">What it is called in the list of what is left out.</param>
    /// <param name="depth">How many objects deep the object that holds it is; 0 for an item that is no member of an object.</param>
    /// <param name="text">The name of the value, with the names of the objects it is inside in front.</param>
    /// <param name="item">The type of the item that is written.</param>
    private WriteHow How(
        MapSource source, SourceValue value, Type core, Way way, PutFunction? put, bool named, string label, int depth, string text, Type item)
    {
        switch (way)
        {
            case Way.Put:
                return new PutHow(
                    put!.Type == typeof(string) && !core.IsValueType && TextTypes.IsWhole(core) && !Conversions.HasCustom(core, typeof(string))
                        ? Planner.ReadText(source, value, core, value.Description, item)
                        : Planner.Read(source, value, put.Type, value.Description, item),
                    put);

            case Way.Runtime:
                return new RuntimeHow(Planner.Read(source, value, typeof(object), value.Description, item));
        }

        // What a kind holds is only known from the item: it can be an element, not a named value.
        if (named && way == Way.Object && !table.IsSource(core) && WriteKinds.IsKind(core))
        {
            return new LeftOutHow(label);
        }

        if (!named || (way == Way.Collection ? Writes.Collection != null : Writes.Nested != null))
        {
            return new CallHow(Planner.Read(source, value, core, value.Description, item), table.Method(core, named, scope));
        }

        if (way == Way.Object && depth is > 0 and < MaxDepth && !table.IsSource(core) && source.Inside(value) is { } inside)
        {
            return new FlatHow(Values(source, inside, text, depth + 1, core, item));
        }

        return new LeftOutHow(label);
    }

    /// <summary>The rule that applies to a value of <paramref name="core"/>, and the put when it is a single value.</summary>
    /// <param name="core">The type of the value, a nullable wrapper removed.</param>
    /// <param name="named">Whether it is written under a name.</param>
    /// <param name="description">What the value is called in messages.</param>
    /// <param name="member">Whether it is a value of an object, as opposed to the item itself: a single value is no item of a source, whatever the source's item type is.</param>
    private (Way Way, PutFunction? Put) Classify(Type core, bool named, string description, bool member = false)
    {
        if (Writes.Exact(core, named) is { } exact)
        {
            return (Way.Put, exact);
        }

        if (Writes.Open(core, named) is { } open)
        {
            return (Way.Put, open);
        }

        if (Writes.Converted(core, named) is { } converted)
        {
            return (Way.Put, converted);
        }

        bool own = table.IsSource(core) && !(member && TargetBinding.IsScalar(core));

        if (core == typeof(object) && !own)
        {
            return (Way.Runtime, null);
        }

        // A column that holds nothing but nulls says it is a DBNull: it is written as the null it is.
        if (!own && core == typeof(DBNull))
        {
            return (Way.Runtime, null);
        }

        // An item of a kind is read and written through the kind's own method.
        if (!own && WriteKinds.IsKind(core))
        {
            return (Way.Object, null);
        }

        if (!own && (DictionarySource.Lookup(core) != null || (table.Target.HasTextKeys && KeyTexts.Of(core) is { } entry && AreNames(entry.Key))))
        {
            return (Way.Dictionary, null);
        }

        // A sequence that does not say what it holds has objects for elements.
        if (!own && (CollectionMaps.ElementType(core) != null || Routes.IsSequence(core)))
        {
            return (Way.Collection, null);
        }

        if (!own && TargetBinding.IsScalar(core))
        {
            if ((Writes.Lossless(core, named) ?? Writes.Boxed(named)) is { } put)
            {
                return (Way.Put, put);
            }

            if (TextTypes.HasParts(core))
            {
                return (Way.Object, null);
            }

            throw new InvalidOperationException(
                $"{description} cannot be written by {table.Target.GetType().Name}: it has no {(named ? "Put" : "PutElement")} for {core.Name}, "
                + "and none that takes one without loss.");
        }

        // Its members do not say what it is: they are written only where the target has nothing for the value itself.
        if (!own && TextTypes.IsWhole(core) && Writes.Whole(core, named) is { } whole)
        {
            return (Way.Put, whole);
        }

        return (Way.Object, null);
    }
}
