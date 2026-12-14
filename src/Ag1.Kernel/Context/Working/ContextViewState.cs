using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// What the context panel shows of a session, folded from its journal events (context pass 2B): the last compile's view by kind, its
/// working memory with Auto's last inputs, and the last rewrite. The Host folds a session's stream into one to answer <c>context.read</c>,
/// and keeps one per session up to date to send <c>context.updated</c>; both give the same body for the same journal.
/// </summary>
public sealed class ContextViewState
{
    private ContextCompiled? _compiled;
    private ContextRebased? _rewrite;
    private WorkingInputs? _inputs;

    /// <summary>
    /// For the Settings page (2026-12-03): where Auto starts a model's sessions before any has shown what it needs, in one sentence for
    /// a person, such as "Starts at 48K for a model on this PC and adjusts as each session shows what it needs."
    /// </summary>
    public static string Starting(int window, bool selfHosted, string where) => ContextWords.Starting(window, selfHosted, where);

    /// <summary>Takes in one event of the session's stream; every other kind is ignored.</summary>
    public void Apply(EventPayload payload)
    {
        switch (payload)
        {
            case ContextCompiled { Compile: { } report } compiled:
                _compiled = compiled;
                _inputs = report.Working?.Inputs ?? (report.Working?.Mode == WorkingMode.Auto ? _inputs : null);
                break;
            case ContextRebased rebased:
                _rewrite = rebased;
                break;
            default:
                break;
        }
    }

    /// <summary>The panel's body for <paramref name="sessionId"/>.</summary>
    public ContextViewBody Body(SessionId sessionId)
    {
        if (_compiled is not { Compile: { } report } compiled)
        {
            return new ContextViewBody(sessionId, Sent: false, WorkingSetting.AutoWord, 0, 0, "Nothing has been sent to the model yet.", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null);
        }

        long total = compiled.Stats.ExactTokens ?? compiled.Stats.EstimatedTokens;

        // A compile of a build before the view was reported: all of it counts as conversation.
        ViewReport view = report.View ?? new ViewReport(0, 0, 0, 0, 0, total, 0, total, 0, 0, 0, 0);
        long ceiling = report.Working?.Ceiling ?? report.Target;
        long lowWater = report.Working?.LowWater ?? report.LowWater;
        return new ContextViewBody(
            sessionId,
            Sent: true,
            report.Working is { } working ? WorkingSetting.WordOf(working.Mode) : "model",
            ceiling,
            lowWater,
            ContextWords.Reason(report.Working, _inputs, report.Target),
            view.SystemPrompt,
            view.Tools,
            view.McpTools,
            view.Memory,
            view.WorkingState,
            view.Messages,
            view.ToolResults,
            view.Total,
            view.Window,
            view.Reserved,
            Math.Max(0, view.Window - view.Total - view.Reserved),
            view.OutsideView,
            view.Retrievable,
            _rewrite is null ? null : ContextWords.Rewrite(_rewrite),
            view.Instructions,
            view.Instructions is null ? null : compiled.Parts?.Instructions?.File);
    }
}
