using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ag1.Analyzers;

/// <summary>
/// AG1005: a [Secret] type must not be named in a [JsonSerializable] attribute, be a LoggerMessage parameter,
/// appear in an interpolation hole, or have a ToString that returns anything but a constant. A [Secret] record
/// must override ToString, because the generated one prints every member.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SecretEscapesAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.SecretEscapes);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            KnownTypes known = KnownTypes.Create(start.Compilation);
            if (known.Secret is null)
            {
                return;
            }

            start.RegisterSymbolAction(symbolContext => AnalyzeType(symbolContext, known), SymbolKind.NamedType);
            start.RegisterSymbolAction(symbolContext => AnalyzeLoggerMethod(symbolContext, known), SymbolKind.Method);
            start.RegisterOperationAction(operationContext => AnalyzeInterpolation(operationContext, known), OperationKind.Interpolation);
            start.RegisterOperationAction(operationContext => AnalyzeToStringReturn(operationContext, known), OperationKind.Return);
        });
    }

    private static void AnalyzeType(SymbolAnalysisContext context, KnownTypes known)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        foreach (AttributeData attribute in type.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(attribute.AttributeClass, known.JsonSerializable)
                && attribute.ConstructorArguments.Length > 0
                && attribute.ConstructorArguments[0].Value is ITypeSymbol serialized
                && KnownTypes.FindMarked(serialized, known.Secret) is { } secret)
            {
                Location location = attribute.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken).GetLocation()
                    ?? type.Locations[0];
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.SecretEscapes, location, secret.Name, "is named in a [JsonSerializable] attribute"));
            }
        }

        if (known.IsSecret(type) && type.IsRecord && HasGeneratedToString(type))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.SecretEscapes,
                type.Locations[0],
                type.Name,
                "is a record whose generated ToString prints its members; override ToString to return a constant"));
        }
    }

    private static bool HasGeneratedToString(INamedTypeSymbol type)
    {
        foreach (ISymbol member in type.GetMembers("ToString"))
        {
            if (member is IMethodSymbol { Parameters.Length: 0 } method)
            {
                return method.IsImplicitlyDeclared;
            }
        }

        return false;
    }

    private static void AnalyzeLoggerMethod(SymbolAnalysisContext context, KnownTypes known)
    {
        var method = (IMethodSymbol)context.Symbol;
        if (!KnownTypes.HasAttribute(method, known.LoggerMessage))
        {
            return;
        }

        foreach (IParameterSymbol parameter in method.Parameters)
        {
            if (KnownTypes.FindMarked(parameter.Type, known.Secret) is { } secret)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.SecretEscapes, parameter.Locations[0], secret.Name, "is a LoggerMessage parameter"));
            }
        }
    }

    private static void AnalyzeInterpolation(OperationAnalysisContext context, KnownTypes known)
    {
        var interpolation = (IInterpolationOperation)context.Operation;
        if (interpolation.Expression.Unwrap().Type is { } type && known.IsSecret(type))
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.SecretEscapes, interpolation.Expression.Syntax.GetLocation(), type.Name, "is used in an interpolation hole"));
        }
    }

    private static void AnalyzeToStringReturn(OperationAnalysisContext context, KnownTypes known)
    {
        var returned = (IReturnOperation)context.Operation;
        if (context.ContainingSymbol is IMethodSymbol { Name: "ToString", IsOverride: true, Parameters.Length: 0 } method
            && known.IsSecret(method.ContainingType)
            && returned.ReturnedValue is { } value
            && !value.ConstantValue.HasValue)
        {
            context.ReportDiagnostic(Diagnostic.Create(
                Descriptors.SecretEscapes,
                value.Syntax.GetLocation(),
                method.ContainingType.Name,
                "has a ToString that returns something other than a constant"));
        }
    }
}
