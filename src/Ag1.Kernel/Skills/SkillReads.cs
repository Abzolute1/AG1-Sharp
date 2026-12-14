using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Skills;

/// <summary>
/// A <c>read</c> of a skill (skills of 2026-12-10): run by the Kernel, never by the tool host, so the model's sandbox is given no access to
/// where skills live. The Host reads the skill's folder again and serves it only as the owner enabled it; the part given is the call's
/// result, in the skill's frame, and <c>skill.loaded</c> records it with the result. A skill that is not given is refused in one sentence
/// that says why and what the model can do.
/// </summary>
internal static class SkillReads
{
    /// <summary>The tool a skill read's receipt names, so that no reader of <c>read</c> receipts takes it for a file of the workspace.</summary>
    public const string ReceiptTool = "skill";

    /// <summary>The tool whose calls with a <c>skill:</c> path are skill reads.</summary>
    public const string ReadTool = "read";

    /// <summary>The operation for <paramref name="call"/>, a <c>read</c> of a skill, which the Kernel runs.</summary>
    public static OperationRequest Request(ExecutionScope scope, ToolCallBlock call, PreparedToolCall prepared, SkillOrder order)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(prepared);
        ToolCatalogEntry entry = prepared.Entry;
        return new OperationRequest(
            entry.Name,
            entry,
            call.Id,
            prepared.ArgsCanonical,
            entry.Effect,
            scope.TierFor(entry.Effect, entry.MinTier),
            MutatesWorkspace: false,
            prepared.TimeoutMs,
            prepared.RuleArguments,
            Target: null,
            Describe: () => scope.Ports.Catalog.Describe(prepared, scope.Environment, null))
        {
            Skill = order,
        };
    }

    /// <summary>What the read gives and the event that records it.</summary>
    /// <exception cref="ToolException">The skill, or the part of it asked for, is not given; the message says why.</exception>
    public static KernelPlan Plan(ExecutionScope scope, OperationRecord operation, SkillOrder order)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(order);
        SkillShelf shelf = scope.Options.Skills ?? throw new ToolException(ErrorCodes.SkillUnknown, SkillRefusals.NoSkills);
        string? meant = SkillNearMiss.NameIn(shelf, order.Path);
        if (order.Name is not { } name)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, meant is null ? SkillRefusals.BadPath(order.Path) : $"skill:{order.Path} is not the form of a skill's path. {SkillNearMiss.Line(meant)}");
        }

        SkillLookup found = shelf.Source.Look(name, order.File);
        if (found.State == SkillLookupState.Unknown && meant is not null && !string.Equals(meant, name, StringComparison.Ordinal))
        {
            throw new ToolException(ErrorCodes.SkillUnknown, $"No skill named {name} is installed. {SkillNearMiss.Line(meant)}");
        }

        if (found.State != SkillLookupState.Served || found.Digest is null || !Sha256Digest.TryParse(found.Digest, out Sha256Digest digest))
        {
            throw new ToolException(CodeOf(found.State), SkillRefusals.Of(found));
        }

        SkillText text = SkillText.Serve(found, order.Offset, order.Limit);
        // A read of a skill the tail said applies to this turn's request is the harness's trigger; any other the model's own.
        string trigger = scope.Record.Context.Skills.Suggested.Contains(name, StringComparer.Ordinal) ? SkillTriggers.Harness : SkillTriggers.Model;
        return new KernelPlan([new SkillLoaded(name, trigger, digest, text.Bytes, operation.Id, order.File)], text.ToJson());
    }

    /// <summary>The framed text of a skill read's receipt; null for any other receipt.</summary>
    public static string? Framed(ToolReceipt receipt) =>
        receipt is { Tool: ReceiptTool, Error: null } && SkillText.FromJson(receipt.Data) is { } text ? SkillFrame.Render(text) : null;

    private static ErrorCode CodeOf(SkillLookupState state) => state switch
    {
        SkillLookupState.Unknown or SkillLookupState.NoFile => ErrorCodes.SkillUnknown,
        SkillLookupState.Unusable => ErrorCodes.SkillUnusable,
        _ => ErrorCodes.SkillRefused,
    };
}
