using System.Linq.Expressions;
using System.Reflection;

namespace IsomerAce;

/// <summary>
/// Writes a plan down as an expression tree, for query providers that
/// translate it (to SQL, say) and so fetch only what the target needs.
/// </summary>
/// <remarks>
/// The plan is the one the compiled mapper follows, so constructor, members
/// and sources are picked by the same rules. The result is plain construction:
/// <code>
/// source => new OrderDto
/// {
///     Id = source.Id,
///     CustomerName = source.Customer.Name,
///     Lines = source.Lines.Select(line => new LineDto { ... }).ToList(),
///     ShipTo = source.ShipTo == null ? null : new AddressDto { ... },
/// }
/// </code>
/// Differences from the compiled mapper: paths are not guarded against null
/// (providers that translate do that themselves), a member whose pair is
/// already being built further out is left unset (a tree cannot recurse),
/// derived pairs and preserved references do not apply, and a value that
/// cannot be written as an expression, such as a plain function, is an error.
/// As in the compiled mapper, an object that only its constructor makes and a
/// struct for a member that can be null are made only when one of their values is there, and one whose
/// constructor refuses a value that is null or an empty text is left out (<see cref="GuardedConstruction{TConstructor, TTarget, TMember}"/>).
/// Conversions are written the way providers translate: a cast between
/// numbers, <c>ToString()</c> for text.
/// </remarks>
internal static class PlanExpressions
{
    public static Expression<Func<TSource, TTarget>> Build<TSource, TTarget>(MapOptions options)
    {
        ParameterExpression source = Expression.Parameter(typeof(TSource), "source");
        Expression body = new Builder().Target(source, typeof(TTarget), options);

        return Expression.Lambda<Func<TSource, TTarget>>(body, source);
    }

    private sealed class Builder
    {
        /// <summary>The pairs being built, outermost first.</summary>
        private readonly List<(Type Source, Type Target)> _building = [];

        public Expression Target(Expression source, Type target, MapOptions options)
        {
            _building.Add((source.Type, target));

            try
            {
                return Planner.Plan(target, MapSources.For(source.Type), options.ForQuery()) switch
                {
                    SinglePlan single => Value(single.Value, source) ?? Expression.Default(target),
                    ObjectPlan obj => Object(obj, source),
                    _ => throw new NotSupportedException($"{target.Name} cannot be built inside a query."),
                };
            }
            finally
            {
                _building.RemoveAt(_building.Count - 1);
            }
        }

        /// <summary>Whether what is built is an object that takes the default of a member's type for a null.</summary>
        private bool _takesDefaults;

        private MemberInitExpression Object(ObjectPlan plan, Expression source)
        {
            if (plan.Collections.Length > 0)
            {
                // Leaving it out would give a query whose results silently lack it.
                throw new NotSupportedException(
                    $"{plan.Collections[0].Member.Describe()} is collected across several sources, which cannot be done inside a query. "
                    + "Map the query's results with MapAll.");
            }

            NewExpression create;

            if (plan.Constructor == null)
            {
                create = Expression.New(plan.Target);
            }
            else
            {
                ParameterInfo[] parameters = plan.Constructor.GetParameters();
                create = Expression.New(plan.Constructor, parameters.Select((parameter, i) =>
                    Value(plan.Arguments[i], source) is Expression value
                        ? Placed(value, plan.Arguments[i], parameter.ParameterType, source)
                        : Expression.Default(parameter.ParameterType)));
            }

            List<MemberBinding> bindings = [];

            foreach (MemberPlan member in plan.Members)
            {
                if (Value(member.Value, source) is Expression value)
                {
                    bindings.Add(Expression.Bind(member.Member.Member, Placed(value, member.Value, member.Member.Type, source)));
                }
            }

            return Expression.MemberInit(create, bindings);
        }

        /// <summary>
        /// An object that is built, as the type of its member: null (or the default) where nothing for it is there,
        /// for one that a constructor makes and for a struct whose member can be null. Any other value has the type.
        /// </summary>
        private static Expression Placed(Expression value, ValuePlan? plan, Type type, Expression source)
        {
            if (plan is not BuildPlan { Object: var obj })
            {
                return value;
            }

            Expression made = obj.Arguments.Length > 0 && MayLack(obj) ? Guarded(obj, (MemberInitExpression)value, type, source) : Coerce(value, type);

            return (obj.Arguments.Length > 0 || Nullable.GetUnderlyingType(type) != null) && NothingThere(obj, source) is { } nothing
                ? Expression.Condition(nothing, Expression.Default(type), made)
                : made;
        }

        /// <summary>Whether one of the constructor's arguments has no value, or can be null or an empty text.</summary>
        private static bool MayLack(ObjectPlan plan)
            => Array.Exists(plan.Arguments, argument => argument is not ReadPlan read || !read.Value.Type.IsValueType || Nullable.GetUnderlyingType(read.Value.Type) != null);

        /// <summary>The object made by a call, which gives the default where its constructor refuses a null or an empty text.</summary>
        private static MethodCallExpression Guarded(ObjectPlan plan, MemberInitExpression made, Type type, Expression source)
        {
            // A value that is missing is a null, also for a parameter that cannot be one: it is passed the default, and is known as missing.
            Expression Argument(Expression argument, ValuePlan? value)
            {
                Expression none = Expression.Constant(null, typeof(object));
                Expression boxed = Expression.Convert(argument, typeof(object));

                return value is null ? none
                    : value is ReadPlan read && Nullable.GetUnderlyingType(read.Value.Type) != null && read.Value.ToExpression(source) is { } loaded
                        ? Expression.Condition(Expression.Equal(loaded, Expression.Constant(null, loaded.Type)), none, boxed)
                    : boxed;
            }

            static Expression Boxed(IEnumerable<Expression> values) => Expression.NewArrayInit(typeof(object), values.Select(value => Expression.Convert(value, typeof(object))));

            Type constructor = Expression.GetDelegateType([.. made.NewExpression.Constructor!.GetParameters().Select(parameter => parameter.ParameterType), made.Type]);
            MethodInfo method = typeof(GuardedConstruction<,,>).MakeGenericType(constructor, made.Type, type).GetMethod(nameof(GuardedConstruction<Action, object, object>.Make))!;
            MemberAssignment[] members = [.. made.Bindings.Cast<MemberAssignment>()];

            return Expression.Call(method,
                Expression.NewArrayInit(typeof(object), made.NewExpression.Arguments.Zip(plan.Arguments, Argument)),
                Expression.NewArrayInit(typeof(string), members.Select(member => Expression.Constant(member.Member.Name))),
                Boxed(members.Select(member => member.Expression)));
        }

        /// <summary>Whether every value of an object is null, as an expression; null where one of them always is there.</summary>
        private static Expression? NothingThere(ObjectPlan plan, Expression source)
        {
            Expression? all = null;

            foreach (ValuePlan? value in plan.Arguments.Concat(plan.Members.Select(member => member.Value)))
            {
                Expression? missing;

                switch (value)
                {
                    case ReadPlan read:
                        Expression loaded = read.Value.ToExpression(source) ?? throw read.Value.NoExpression(read.Target);
                        missing = loaded.Type.IsValueType && Nullable.GetUnderlyingType(loaded.Type) == null
                            ? null
                            : Expression.Equal(loaded, Expression.Constant(null, loaded.Type));
                        break;

                    case BuildPlan build:
                        missing = NothingThere(build.Object, source);
                        break;

                    default:
                        continue;
                }

                if (missing == null)
                {
                    return null;
                }

                all = all == null ? missing : Expression.AndAlso(all, missing);
            }

            return all;
        }

        /// <summary>The planned value as an expression, or null to leave it unset.</summary>
        private Expression? Value(ValuePlan? plan, Expression source)
        {
            switch (plan)
            {
                case ConstantPlan constant:
                    return Expression.Constant(constant.Value, constant.Type);

                case BuildPlan build:
                    bool before = _takesDefaults;
                    _takesDefaults = before || build.Object.Arguments.Length > 0 || build.Object.Target.IsValueType;
                    MemberInitExpression built = Object(build.Object, source);
                    _takesDefaults = before;
                    return built;

                case ReadPlan read:
                    Expression value = read.Value.ToExpression(source) ?? throw read.Value.NoExpression(read.Target);
                    return Convert(value, read.To, read.Target);

                default:
                    return null;
            }
        }

        /// <summary>
        /// <paramref name="value"/> as a <paramref name="to"/>, or null to
        /// leave the member unset because its pair is already being built.
        /// </summary>
        private Expression? Convert(Expression value, Type to, string description)
        {
            Type from = value.Type;

            if (from == to)
            {
                return value;
            }

            if (!to.IsValueType && to.IsAssignableFrom(from))
            {
                return Expression.Convert(value, to);
            }

            Type fromValue = Nullable.GetUnderlyingType(from) ?? from;
            Type toValue = Nullable.GetUnderlyingType(to) ?? to;

            // The compiled mapper leaves such a member alone; a cast of a null fails.
            if (_takesDefaults && fromValue != from && toValue == to && IsCast(fromValue, toValue))
            {
                return Expression.Convert(Expression.Coalesce(value, Expression.Default(fromValue)), to);
            }

            // T and T?, and what the language converts between: numbers and enums.
            if (IsCast(fromValue, toValue))
            {
                return Expression.Convert(value, to);
            }

            if (toValue == typeof(string) && fromValue.IsValueType)
            {
                MethodInfo toString = fromValue.GetMethod(nameof(ToString), Type.EmptyTypes)!;
                return WhenNotNull(value, to, present => Expression.Call(present, toString));
            }

            if (CollectionMaps.Describe(from, to) is { } collection && Conversions.Find(fromValue, toValue) == null)
            {
                Expression items = value;

                if (collection.FromElement != collection.ToElement)
                {
                    ParameterExpression item = Expression.Parameter(collection.FromElement, "item");
                    Expression mapped = Convert(item, collection.ToElement, description)
                        ?? throw new InvalidOperationException($"{description} is a collection of a type that contains itself.");

                    items = Expression.Call(typeof(Enumerable), nameof(Enumerable.Select),
                        [collection.FromElement, collection.ToElement], items, Expression.Lambda(mapped, item));
                }

                return Coerce(Expression.Call(typeof(Enumerable), collection.Method, [collection.ToElement], items), to);
            }

            ValueConversion conversion = ValueConversion.Find(fromValue, toValue);

            switch (conversion.Kind)
            {
                case ConversionKind.Method:
                case ConversionKind.Collection:
                    return WhenNotNull(value, to, present => Expression.Call(conversion.Method!, present));

                case ConversionKind.Runtime:
                    return WhenNotNull(value, to, present => Expression.Call(
                        ValueConversion.AtRunTime(to).Method!, Expression.Convert(present, typeof(object))));

                case ConversionKind.ObjectPair:
                    if (_building.Contains((from, to)))
                    {
                        return null;
                    }

                    MapOptions options = (MapOptions)typeof(Mapper<,>).MakeGenericType(from, to)
                        .GetProperty("Options", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

                    return WhenNotNull(value, to, present => Target(present, to, options));

                default:
                    throw new InvalidOperationException(
                        $"There is no mapping from {from.Name} to {to.Name} for {description} in a query.");
            }
        }

        /// <summary>
        /// value == null ? default : convert(value), where the value can be
        /// null; else just the conversion. A nullable value is unwrapped first.
        /// </summary>
        private static Expression WhenNotNull(Expression value, Type to, Func<Expression, Expression> convert)
        {
            Type from = value.Type;
            Type? underlying = Nullable.GetUnderlyingType(from);

            if (from.IsValueType && underlying == null)
            {
                return Coerce(convert(value), to);
            }

            Expression present = underlying == null ? value : Expression.Convert(value, underlying);

            return Expression.Condition(
                Expression.Equal(value, Expression.Constant(null, from)),
                Expression.Default(to),
                Coerce(convert(present), to));
        }

        private static Expression Coerce(Expression value, Type to)
            => value.Type == to ? value : Expression.Convert(value, to);

        private static bool IsCast(Type from, Type to) => from == to || (IsNumberOrEnum(from) && IsNumberOrEnum(to));

        private static bool IsNumberOrEnum(Type type)
            => type.IsEnum || type == typeof(decimal)
                || (type.IsPrimitive && type != typeof(bool) && type != typeof(IntPtr) && type != typeof(UIntPtr));
    }
}

/// <summary>
/// Makes, inside a query, an object from prefixed values that only a constructor with parameters makes: the default where
/// the constructor refuses what it is given and one of the values is null or an empty text, as the compiled mapper has it.
/// A provider that translates runs it on the values it has fetched. Everything that says what is made is a type: a query is
/// kept by its shape, and one that holds an object of a class the provider does not know is refused.
/// </summary>
/// <typeparam name="TConstructor">A delegate with the parameters of the constructor.</typeparam>
/// <typeparam name="TTarget">What is made.</typeparam>
/// <typeparam name="TMember">The type of the member it is for: the target, or the target as a nullable.</typeparam>
internal static class GuardedConstruction<TConstructor, TTarget, TMember>
{
    private static readonly ConstructorInfo Constructor
        = typeof(TTarget).GetConstructor([.. typeof(TConstructor).GetMethod("Invoke")!.GetParameters().Select(parameter => parameter.ParameterType)])!;

    public static TMember? Make(object?[] arguments, string[] names, object?[] values)
    {
        object made;

        try
        {
            made = Constructor.Invoke(arguments);
        }
        catch (TargetInvocationException) when (Array.Exists(arguments, argument => argument is null or ""))
        {
            return default;
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }

        for (int i = 0; i < names.Length; i++)
        {
            foreach (MemberInfo member in typeof(TTarget).GetMember(names[i], BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                (member as PropertyInfo)?.SetValue(made, values[i]);
                (member as FieldInfo)?.SetValue(made, values[i]);
            }
        }

        return (TMember)made;
    }
}
