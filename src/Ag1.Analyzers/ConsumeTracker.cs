using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Ag1.Analyzers;

/// <summary>
/// Collects, for one method body, every consuming use of a single-use variable and every reference to one.
/// Source order stands in for control flow, which is deliberately conservative: a read that follows a consuming
/// call in the text is treated as a read after consumption.
/// </summary>
internal sealed class ConsumeTracker
{
    private readonly KnownTypes _known;
    private readonly ConcurrentBag<ConsumingUse> _consumingUses = [];
    private readonly ConcurrentBag<Reference> _references = [];

    public ConsumeTracker(KnownTypes known) => _known = known;

    public IEnumerable<ConsumingUse> ConsumingUses => _consumingUses;

    public void Visit(OperationAnalysisContext context)
    {
        IOperation operation = context.Operation;
        if (operation.TryGetConsumingUse(_known, out ISymbol consumed, out TextSpan callSpan))
        {
            _consumingUses.Add(new ConsumingUse(consumed, callSpan, operation));
        }

        if (operation is ILocalReferenceOperation or IParameterReferenceOperation
            && operation.SingleUseVariable(_known) is { } variable)
        {
            _references.Add(new Reference(variable, operation, IsWrite(operation), IsReturned(operation)));
        }
    }

    /// <summary>References that come, in source order, after the first consuming use of the same variable.</summary>
    public IEnumerable<Reference> ReferencesAfterConsume()
    {
        var firstConsumeEnd = new Dictionary<ISymbol, int>(SymbolEqualityComparer.Default);
        foreach (ConsumingUse use in _consumingUses)
        {
            if (!firstConsumeEnd.TryGetValue(use.Variable, out int end) || use.CallSpan.End < end)
            {
                firstConsumeEnd[use.Variable] = use.CallSpan.End;
            }
        }

        foreach (Reference reference in _references)
        {
            if (firstConsumeEnd.TryGetValue(reference.Variable, out int end) && reference.Operation.Syntax.SpanStart >= end)
            {
                yield return reference;
            }
        }
    }

    private static bool IsWrite(IOperation reference) => reference.Parent switch
    {
        IAssignmentOperation assignment => ReferenceEquals(assignment.Target, reference),
        IArgumentOperation { Parameter.RefKind: RefKind.Out } => true,
        _ => false,
    };

    private static bool IsReturned(IOperation reference)
    {
        IOperation? parent = reference.Parent;
        while (parent is IConversionOperation or IParenthesizedOperation)
        {
            parent = parent.Parent;
        }

        return parent is IReturnOperation;
    }

    internal readonly struct ConsumingUse
    {
        public ConsumingUse(ISymbol variable, TextSpan callSpan, IOperation operation)
        {
            Variable = variable;
            CallSpan = callSpan;
            Operation = operation;
        }

        public ISymbol Variable { get; }

        public TextSpan CallSpan { get; }

        public IOperation Operation { get; }
    }

    internal readonly struct Reference
    {
        public Reference(ISymbol variable, IOperation operation, bool isWrite, bool isReturned)
        {
            Variable = variable;
            Operation = operation;
            IsWrite = isWrite;
            IsReturned = isReturned;
        }

        public ISymbol Variable { get; }

        public IOperation Operation { get; }

        public bool IsWrite { get; }

        public bool IsReturned { get; }
    }
}
