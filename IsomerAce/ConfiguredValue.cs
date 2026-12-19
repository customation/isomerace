using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;

namespace IsomerAce;

/// <summary>
/// A value the caller configured for a target member: a function of the
/// source, and for use in queries the same thing as an expression.
/// </summary>
/// <param name="function">A <c>Func&lt;TSource, TMember&gt;</c>.</param>
/// <param name="expression">The function as an expression, when it was configured as one.</param>
/// <param name="member">The member it is for, in words: "OrderDto.Total".</param>
/// <param name="context">The type of the value for the call that the function asks for, when it does.</param>
internal sealed class ConfiguredValue(Delegate function, LambdaExpression? expression, string member, Type? context = null) : SourceValue
{
    private readonly MethodInfo _invoke = function.GetType().GetMethod("Invoke")!;

    public override Type Type => _invoke.ReturnType;

    public override string Description => $"The value configured for {member}";

    public override bool CanBeNull => !Type.IsValueType || Nullable.GetUnderlyingType(Type) != null;

    public override void EmitLoad(EmitContext context)
    {
        context.EmitConstant(function, function.GetType());
        context.IL.Emit(OpCodes.Ldarg_1);
        context.IL.Emit(OpCodes.Callvirt, _invoke);
    }

    public override Expression? ToExpression(Expression source)
        => expression == null ? null : new ParameterReplacer(expression.Parameters[0], source).Visit(expression.Body);

    public override Exception NoExpression(string target)
        => new NotSupportedException(context == null
            ? $"{member} is set by a function, which a query cannot run. Configure it with SetExpression to use it in queries."
            : $"{member} is set by a function that takes a value for the call ({context.Name}), which a query cannot run. Configure it with SetExpression to use it in queries.");

    /// <summary>Puts an expression in place of a lambda's parameter.</summary>
    private sealed class ParameterReplacer(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => node == parameter ? replacement : base.VisitParameter(node);
    }
}
