using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ag1.Analyzers;

/// <summary>
/// AG1002: a [SingleUse] value must not be put where it outlives the statement that holds it - a field, a
/// property, an array or collection element, a tuple - or be captured by a lambda or local function. Types marked
/// [TicketCustodian] are exempt.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SingleUseStoredAnalyzer : DiagnosticAnalyzer
{
    private static readonly ImmutableHashSet<string> CollectionInsertMethods = ImmutableHashSet.Create(
        StringComparer.Ordinal, "Add", "AddFirst", "AddLast", "AddRange", "Enqueue", "Insert", "Push", "TryAdd");

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.SingleUseStored);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            KnownTypes known = KnownTypes.Create(start.Compilation);
            if (known.SingleUse is null)
            {
                return;
            }

            start.RegisterOperationAction(
                operationContext => AnalyzeAssignment(operationContext, known),
                OperationKind.SimpleAssignment,
                OperationKind.CoalesceAssignment);
            start.RegisterOperationAction(
                operationContext => AnalyzeInitializer(operationContext, known),
                OperationKind.FieldInitializer,
                OperationKind.PropertyInitializer);
            start.RegisterOperationAction(
                operationContext => AnalyzeElements(operationContext, known),
                OperationKind.ArrayInitializer,
                OperationKind.CollectionExpression,
                OperationKind.Tuple);
            start.RegisterOperationAction(operationContext => AnalyzeInvocation(operationContext, known), OperationKind.Invocation);
            start.RegisterOperationAction(
                operationContext => AnalyzeCapture(operationContext, known),
                OperationKind.LocalReference,
                OperationKind.ParameterReference);
            start.RegisterSymbolAction(symbolContext => AnalyzePrimaryConstructor(symbolContext, known), SymbolKind.NamedType);
        });
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context, KnownTypes known)
    {
        var assignment = (IAssignmentOperation)context.Operation;
        if (!known.IsSingleUse(assignment.Value.Unwrap().Type) || known.IsInCustodian(context.ContainingSymbol))
        {
            return;
        }

        string? destination = assignment.Target.Unwrap() switch
        {
            IFieldReferenceOperation field when !known.IsInCustodian(field.Field) =>
                field.Field.IsStatic ? "assigned to a static field" : "assigned to a field",
            IPropertyReferenceOperation { Property.IsIndexer: true } => "stored in a collection element",
            IPropertyReferenceOperation property when !known.IsInCustodian(property.Property) => "assigned to a property",
            IArrayElementReferenceOperation => "stored in an array element",
            _ => null,
        };
        if (destination is not null)
        {
            Report(context, assignment.Value, destination);
        }
    }

    private static void AnalyzeInitializer(OperationAnalysisContext context, KnownTypes known)
    {
        var initializer = (ISymbolInitializerOperation)context.Operation;
        if (known.IsSingleUse(initializer.Value.Unwrap().Type) && !known.IsInCustodian(context.ContainingSymbol))
        {
            Report(context, initializer.Value, initializer is IFieldInitializerOperation ? "assigned to a field" : "assigned to a property");
        }
    }

    private static void AnalyzeElements(OperationAnalysisContext context, KnownTypes known)
    {
        if (known.IsInCustodian(context.ContainingSymbol))
        {
            return;
        }

        (ImmutableArray<IOperation> elements, string destination) = context.Operation switch
        {
            IArrayInitializerOperation array => (array.ElementValues, "stored in an array element"),
            ICollectionExpressionOperation collection => (collection.Elements, "stored in a collection element"),
            ITupleOperation tuple => (tuple.Elements, "stored in a tuple element"),
            _ => (ImmutableArray<IOperation>.Empty, string.Empty),
        };
        foreach (IOperation element in elements)
        {
            if (known.IsSingleUse(element.Unwrap().Type))
            {
                Report(context, element, destination);
            }
        }
    }

    private static void AnalyzeInvocation(OperationAnalysisContext context, KnownTypes known)
    {
        var invocation = (IInvocationOperation)context.Operation;
        IMethodSymbol method = invocation.TargetMethod;
        if (!CollectionInsertMethods.Contains(method.Name)
            || known.Enumerable is null
            || !method.ContainingType.AllInterfaces.Contains(known.Enumerable, SymbolEqualityComparer.Default)
            || known.IsInCustodian(context.ContainingSymbol))
        {
            return;
        }

        foreach (IArgumentOperation argument in invocation.Arguments)
        {
            if (known.IsSingleUse(argument.Value.Unwrap().Type))
            {
                Report(context, argument.Value, "stored in a collection element");
            }
        }
    }

    private static void AnalyzeCapture(OperationAnalysisContext context, KnownTypes known)
    {
        ISymbol? variable = context.Operation.SingleUseVariable(known);
        IMethodSymbol? function = context.Operation.EnclosingFunction();
        if (variable is null
            || function is null
            || SymbolEqualityComparer.Default.Equals(variable.ContainingSymbol, function)
            || known.IsInCustodian(context.ContainingSymbol))
        {
            return;
        }

        Report(context, context.Operation, "captured by a lambda or local function");
    }

    /// <summary>A primary-constructor parameter is stored in a hidden field as soon as a member reads it.</summary>
    private static void AnalyzePrimaryConstructor(SymbolAnalysisContext context, KnownTypes known)
    {
        var type = (INamedTypeSymbol)context.Symbol;
        if (known.IsInCustodian(type))
        {
            return;
        }

        foreach (IMethodSymbol constructor in type.InstanceConstructors)
        {
            if (constructor.DeclaringSyntaxReferences.Length == 0
                || constructor.DeclaringSyntaxReferences[0].GetSyntax(context.CancellationToken) is not TypeDeclarationSyntax)
            {
                continue;
            }

            foreach (IParameterSymbol parameter in constructor.Parameters)
            {
                if (known.IsSingleUse(parameter.Type))
                {
                    context.ReportDiagnostic(Diagnostic.Create(
                        Descriptors.SingleUseStored,
                        parameter.Locations[0],
                        parameter.Type.Name,
                        "captured by a primary constructor"));
                }
            }
        }
    }

    private static void Report(OperationAnalysisContext context, IOperation value, string destination) =>
        context.ReportDiagnostic(Diagnostic.Create(
            Descriptors.SingleUseStored,
            value.Syntax.GetLocation(),
            value.Unwrap().Type?.Name ?? "value",
            destination));
}
