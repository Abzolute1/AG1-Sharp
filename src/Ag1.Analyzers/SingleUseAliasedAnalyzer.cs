using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ag1.Analyzers;

/// <summary>
/// AG1004: a [SingleUse] value must have one name. Reports <c>var b = a;</c>, the same value passed to two
/// parameters of one call, and a value returned after a consuming use.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class SingleUseAliasedAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.SingleUseAliased);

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

            start.RegisterOperationAction(operationContext => AnalyzeDeclarator(operationContext, known), OperationKind.VariableDeclarator);
            start.RegisterOperationAction(operationContext => AnalyzeAssignment(operationContext, known), OperationKind.SimpleAssignment);
            start.RegisterOperationAction(
                operationContext => AnalyzeArguments(operationContext, known),
                OperationKind.Invocation,
                OperationKind.ObjectCreation);
            start.RegisterOperationBlockStartAction(blockStart =>
            {
                var tracker = new ConsumeTracker(known);
                blockStart.RegisterOperationAction(
                    tracker.Visit,
                    OperationKind.Invocation,
                    OperationKind.Argument,
                    OperationKind.LocalReference,
                    OperationKind.ParameterReference);
                blockStart.RegisterOperationBlockEndAction(blockEnd => ReportReturns(blockEnd, tracker));
            });
        });
    }

    private static void AnalyzeDeclarator(OperationAnalysisContext context, KnownTypes known)
    {
        var declarator = (IVariableDeclaratorOperation)context.Operation;
        if (declarator.Initializer?.Value.SingleUseVariable(known) is { } source)
        {
            Report(context, declarator.Syntax.GetLocation(), source, "is copied to a second variable");
        }
    }

    private static void AnalyzeAssignment(OperationAnalysisContext context, KnownTypes known)
    {
        var assignment = (ISimpleAssignmentOperation)context.Operation;
        if (assignment.Target.Unwrap() is ILocalReferenceOperation or IParameterReferenceOperation
            && assignment.Value.SingleUseVariable(known) is { } source)
        {
            Report(context, assignment.Syntax.GetLocation(), source, "is copied to a second variable");
        }
    }

    private static void AnalyzeArguments(OperationAnalysisContext context, KnownTypes known)
    {
        ImmutableArray<IArgumentOperation> arguments = context.Operation switch
        {
            IInvocationOperation invocation => invocation.Arguments,
            IObjectCreationOperation creation => creation.Arguments,
            _ => ImmutableArray<IArgumentOperation>.Empty,
        };

        var seen = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
        foreach (IArgumentOperation argument in arguments)
        {
            if (argument.Value.SingleUseVariable(known) is { } variable && !seen.Add(variable))
            {
                Report(context, argument.Syntax.GetLocation(), variable, "is passed to two parameters of one call");
            }
        }
    }

    private static void ReportReturns(OperationBlockAnalysisContext context, ConsumeTracker tracker)
    {
        foreach (ConsumeTracker.Reference reference in tracker.ReferencesAfterConsume())
        {
            if (reference.IsReturned)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.SingleUseAliased,
                    reference.Operation.Syntax.GetLocation(),
                    reference.Variable.Name,
                    "is returned after a consuming use"));
            }
        }
    }

    private static void Report(OperationAnalysisContext context, Location location, ISymbol variable, string problem) =>
        context.ReportDiagnostic(Diagnostic.Create(Descriptors.SingleUseAliased, location, variable.Name, problem));
}
