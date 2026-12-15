using System.Linq.Expressions;
using System.Reflection;

namespace Customation.IsomerAce;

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
                return Planner.Plan(target, MapSources.For(source.Type), options) switch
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
                    Value(plan.Arguments[i], source) ?? Expression.Default(parameter.ParameterType)));
            }

            List<MemberBinding> bindings = [];

            foreach (MemberPlan member in plan.Members)
            {
                if (Value(member.Value, source) is Expression value)
                {
                    bindings.Add(Expression.Bind(member.Member.Member, value));
                }
            }

            return Expression.MemberInit(create, bindings);
        }

        /// <summary>The planned value as an expression, or null to leave it unset.</summary>
        private Expression? Value(ValuePlan? plan, Expression source)
        {
            switch (plan)
            {
                case ConstantPlan constant:
                    return Expression.Constant(constant.Value, constant.Type);

                case BuildPlan build:
                    return Object(build.Object, source);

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

            // T and T?, and what the language converts between: numbers and enums.
            if (fromValue == toValue || (IsNumberOrEnum(fromValue) && IsNumberOrEnum(toValue)))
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

        private static bool IsNumberOrEnum(Type type)
            => type.IsEnum || type == typeof(decimal)
                || (type.IsPrimitive && type != typeof(bool) && type != typeof(IntPtr) && type != typeof(UIntPtr));
    }
}
