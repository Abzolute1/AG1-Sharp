using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Ag1.Analyzers;

/// <summary>
/// AG1003: within one method body, a [SingleUse] local or parameter must not be read after, in source order, it
/// was passed to a [Consumes] parameter or had a [Consumes] method called on it; and it must not be consumed
/// inside a loop, lambda or local function when it is declared outside it. Conservative by design.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UseAfterConsumeAnalyzer : DiagnosticAnalyzer
{
    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.UseAfterConsume);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            KnownTypes known = KnownTypes.Create(start.Compilation);
            if (known.SingleUse is null || known.Consumes is null)
            {
                return;
            }

            start.RegisterOperationBlockStartAction(blockStart =>
            {
                var tracker = new ConsumeTracker(known);
                blockStart.RegisterOperationAction(
                    tracker.Visit,
                    OperationKind.Invocation,
                    OperationKind.Argument,
                    OperationKind.LocalReference,
                    OperationKind.ParameterReference);
                blockStart.RegisterOperationBlockEndAction(blockEnd => Report(blockEnd, tracker));
            });
        });
    }

    private static void Report(OperationBlockAnalysisContext context, ConsumeTracker tracker)
    {
        foreach (ConsumeTracker.Reference reference in tracker.ReferencesAfterConsume())
        {
            // A write does not read the consumed value; a return after use is AG1004's finding.
            if (!reference.IsWrite && !reference.IsReturned)
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.UseAfterConsume,
                    reference.Operation.Syntax.GetLocation(),
                    reference.Variable.Name,
                    "is read after a consuming use"));
            }
        }

        foreach (ConsumeTracker.ConsumingUse use in tracker.ConsumingUses)
        {
            if (IsRepeatable(use, context.CancellationToken))
            {
                context.ReportDiagnostic(Diagnostic.Create(
                    Descriptors.UseAfterConsume,
                    use.Operation.Syntax.GetLocation(),
                    use.Variable.Name,
                    "is consumed inside a loop, lambda or local function but is declared outside it"));
            }
        }
    }

    /// <summary>Whether the consuming use sits in code that can run more than once per declaration of the variable.</summary>
    private static bool IsRepeatable(ConsumeTracker.ConsumingUse use, CancellationToken cancellationToken)
    {
        if (use.Variable.DeclaringSyntaxReferences.Length == 0)
        {
            return false;
        }

        TextSpan declaration = use.Variable.DeclaringSyntaxReferences[0].GetSyntax(cancellationToken).Span;
        for (IOperation? parent = use.Operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is ILoopOperation or IAnonymousFunctionOperation or ILocalFunctionOperation
                && !parent.Syntax.Span.Contains(declaration))
            {
                return true;
            }
        }

        return false;
    }
}
