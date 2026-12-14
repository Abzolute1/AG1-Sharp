using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Ag1.Analyzers;

/// <summary>
/// AG1006 (design spec §10.3, revision 11): <c>Task.Result</c>, any overload of <c>Task.Wait</c>, and
/// <c>GetResult()</c> of a task's or value task's awaiter, used anywhere but in a method named <c>Main</c> or the
/// compilation's entry point. It enforces the exemption that the banned-symbol analyzer cannot express. A lambda or a
/// local function is a method of its own and is not exempt, even inside <c>Main</c>.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class BlockingWaitAnalyzer : DiagnosticAnalyzer
{
    private static readonly string[] Awaiters =
    [
        "System.Runtime.CompilerServices.TaskAwaiter",
        "System.Runtime.CompilerServices.TaskAwaiter`1",
        "System.Runtime.CompilerServices.ValueTaskAwaiter",
        "System.Runtime.CompilerServices.ValueTaskAwaiter`1",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable+ConfiguredTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredTaskAwaitable`1+ConfiguredTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable+ConfiguredValueTaskAwaiter",
        "System.Runtime.CompilerServices.ConfiguredValueTaskAwaitable`1+ConfiguredValueTaskAwaiter",
    ];

    /// <inheritdoc />
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        ImmutableArray.Create(Descriptors.BlockingWait);

    /// <inheritdoc />
    public override void Initialize(AnalysisContext context)
    {
        // Generated code is analysed too: a generated Main is allowed by name, anything else generated is not.
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(static start =>
        {
            INamedTypeSymbol? task = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task");
            INamedTypeSymbol? taskOfT = start.Compilation.GetTypeByMetadataName("System.Threading.Tasks.Task`1");
            ImmutableHashSet<INamedTypeSymbol> awaiters = Awaiters
                .Select(name => start.Compilation.GetTypeByMetadataName(name))
                .Where(static type => type is not null)
                .Select(static type => type!)
                .ToImmutableHashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            IMethodSymbol? entryPoint = start.Compilation.GetEntryPoint(start.CancellationToken);

            start.RegisterOperationAction(
                operation =>
                {
                    IMethodSymbol method = ((IInvocationOperation)operation.Operation).TargetMethod;
                    bool waits = (string.Equals(method.Name, "Wait", StringComparison.Ordinal) && !method.IsStatic && SymbolEqualityComparer.Default.Equals(method.ContainingType, task))
                        || (string.Equals(method.Name, "GetResult", StringComparison.Ordinal) && method.Parameters.IsEmpty && awaiters.Contains(method.ContainingType.OriginalDefinition));
                    if (waits)
                    {
                        Report(operation, method.ContainingType.Name + "." + method.Name, entryPoint);
                    }
                },
                OperationKind.Invocation);
            start.RegisterOperationAction(
                operation =>
                {
                    IPropertySymbol property = ((IPropertyReferenceOperation)operation.Operation).Property;
                    if (string.Equals(property.Name, "Result", StringComparison.Ordinal) && SymbolEqualityComparer.Default.Equals(property.ContainingType.OriginalDefinition, taskOfT))
                    {
                        Report(operation, "Task<TResult>.Result", entryPoint);
                    }
                },
                OperationKind.PropertyReference);
        });
    }

    private static void Report(OperationAnalysisContext context, string member, IMethodSymbol? entryPoint)
    {
        if (context.ContainingSymbol is IMethodSymbol { MethodKind: MethodKind.Ordinary } method
            && (string.Equals(method.Name, "Main", StringComparison.Ordinal) || SymbolEqualityComparer.Default.Equals(method, entryPoint))
            && !InsideNestedFunction(context.Operation))
        {
            return;
        }

        context.ReportDiagnostic(Diagnostic.Create(Descriptors.BlockingWait, context.Operation.Syntax.GetLocation(), member));
    }

    /// <summary>Whether the operation lies in a lambda or a local function, which the analysis reports as part of the member around it.</summary>
    private static bool InsideNestedFunction(IOperation operation)
    {
        for (IOperation? parent = operation.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is IAnonymousFunctionOperation or ILocalFunctionOperation)
            {
                return true;
            }
        }

        return false;
    }
}
