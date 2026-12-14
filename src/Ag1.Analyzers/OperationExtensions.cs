using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Ag1.Analyzers;

/// <summary>Small helpers over the operation tree shared by the single-use rules.</summary>
internal static class OperationExtensions
{
    /// <summary>Strips conversions and parentheses, which do not change which value an expression denotes.</summary>
    public static IOperation Unwrap(this IOperation operation)
    {
        while (true)
        {
            switch (operation)
            {
                case IConversionOperation conversion:
                    operation = conversion.Operand;
                    break;
                case IParenthesizedOperation parenthesized:
                    operation = parenthesized.Operand;
                    break;
                default:
                    return operation;
            }
        }
    }

    /// <summary>The local or parameter an expression reads, or null when it is anything else.</summary>
    public static ISymbol? ReferencedVariable(this IOperation? operation) => operation?.Unwrap() switch
    {
        ILocalReferenceOperation local => local.Local,
        IParameterReferenceOperation parameter => parameter.Parameter,
        _ => null,
    };

    /// <summary>The declared type of a local or parameter.</summary>
    public static ITypeSymbol? VariableType(this ISymbol? variable) => variable switch
    {
        ILocalSymbol local => local.Type,
        IParameterSymbol parameter => parameter.Type,
        _ => null,
    };

    /// <summary>The single-use local or parameter an expression reads, or null.</summary>
    public static ISymbol? SingleUseVariable(this IOperation? operation, KnownTypes known)
    {
        ISymbol? variable = operation.ReferencedVariable();
        return known.IsSingleUse(variable.VariableType()) ? variable : null;
    }

    /// <summary>
    /// Recognises a consuming use: a call to a [Consumes] method on a single-use variable, or a single-use variable
    /// passed to a [Consumes] parameter. Returns the variable and the span of the whole call.
    /// </summary>
    public static bool TryGetConsumingUse(this IOperation operation, KnownTypes known, out ISymbol variable, out TextSpan callSpan)
    {
        variable = null!;
        callSpan = default;
        switch (operation)
        {
            case IInvocationOperation invocation when known.IsConsuming(invocation.TargetMethod):
                if (invocation.Instance.SingleUseVariable(known) is { } receiver)
                {
                    variable = receiver;
                    callSpan = invocation.Syntax.Span;
                    return true;
                }

                return false;
            case IArgumentOperation argument when known.IsConsuming(argument.Parameter):
                if (argument.Value.SingleUseVariable(known) is { } passed)
                {
                    variable = passed;
                    callSpan = (argument.Parent ?? argument).Syntax.Span;
                    return true;
                }

                return false;
            default:
                return false;
        }
    }

    /// <summary>The innermost lambda or local function that contains <paramref name="operation"/>, or null.</summary>
    public static IMethodSymbol? EnclosingFunction(this IOperation operation)
    {
        for (IOperation? current = operation.Parent; current is not null; current = current.Parent)
        {
            switch (current)
            {
                case IAnonymousFunctionOperation lambda:
                    return lambda.Symbol;
                case ILocalFunctionOperation localFunction:
                    return localFunction.Symbol;
                default:
                    break;
            }
        }

        return null;
    }
}
