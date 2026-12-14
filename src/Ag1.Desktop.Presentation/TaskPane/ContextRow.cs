using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// One request's compile statistics as the Context tab shows them (plan revision 79, C24): the values of its recorded
/// <c>context.compiled</c>, the cached input tokens of its response and its rebase, re-displayed and never computed again.
/// </summary>
/// <param name="Label">The turn and the request, for example <c>trn_…1a2b / 3</c>.</param>
/// <param name="Report">The recorded statistics; null for a request compiled before journal schema 4.</param>
/// <param name="Cached">The cached input tokens its response reported; null when it reported none.</param>
/// <param name="Rebase">Why it was a rebase; null when it was not one.</param>
public sealed record ContextRow(string Label, CompileReport? Report, int? Cached, string? Rebase)
{
    /// <summary>The row of a recorded request.</summary>
    public static ContextRow Of(ContextCompiled compiled, int? cached, string? rebase)
    {
        ArgumentNullException.ThrowIfNull(compiled);
        string turn = TypedId.Format(compiled.TurnId);
        string shortTurn = turn.Length > 12 ? turn[..4] + "…" + turn[^4..] : turn;
        return new ContextRow(string.Create(CultureInfo.InvariantCulture, $"{shortTurn} / {compiled.Request}"), compiled.Compile, cached, rebase ?? (compiled.Compile?.Rebase == true ? "rebase" : null));
    }

    /// <summary>Whether its statistics were recorded.</summary>
    public bool IsRecorded => Report is not null;

    /// <summary>The tokens before and after compiling, for example <c>12,400 → 8,200 tokens</c>.</summary>
    public string Tokens => Report is { } report
        ? string.Create(CultureInfo.CurrentCulture, $"{report.TokensBefore:N0} → {report.TokensAfter:N0} tokens")
        : "Statistics not recorded: compiled before journal schema 4";

    /// <summary>The working target, the low water, the fixed cost and the headroom, on one line.</summary>
    public string Budget => Report is { } report
        ? string.Create(CultureInfo.CurrentCulture, $"T {report.Target:N0} · L {report.LowWater:N0} · F {report.FixedTokens:N0} · headroom {report.Headroom:N0}")
        : string.Empty;

    /// <summary>The messages at each rung that holds any, and the cached input tokens.</summary>
    public string Detail
    {
        get
        {
            if (Report is not { } report)
            {
                return string.Empty;
            }

            RungCounts rungs = report.AtRung;
            var parts = new List<string>();
            foreach ((int count, string name) in (ReadOnlySpan<(int, string)>)[(rungs.ResultStub, "result stubs"), (rungs.PayloadStub, "payload stubs"), (rungs.ThinkingDropped, "thinking dropped"), (rungs.MetadataEvicted, "metadata evicted"), (rungs.RoundPruned, "rounds pruned"), (rungs.SegmentArchived, "segments archived"), (rungs.Summarised, "summarised")])
            {
                if (count > 0)
                {
                    parts.Add(string.Create(CultureInfo.CurrentCulture, $"{count} {name}"));
                }
            }

            if (Cached is { } cached)
            {
                parts.Add(string.Create(CultureInfo.CurrentCulture, $"{cached:N0} cached"));
            }

            return parts.Count == 0 ? "Nothing reduced" : string.Join(" · ", parts);
        }
    }

    /// <summary>The tokens after compiling against the working target, from 0 to 1, for the row's bar.</summary>
    public double Fill => Report is { Target: > 0 } report ? Math.Clamp((double)report.TokensAfter / report.Target, 0, 1) : 0;

    /// <summary>Whether the row is marked as a rebase.</summary>
    public bool IsRebase => Rebase is not null;

    /// <summary>The rebase marker's words.</summary>
    public string RebaseWords => Rebase is { } reason ? "Rebase: " + reason : string.Empty;

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName => string.Join(". ", new[] { "Request " + Label, Tokens, Budget, Detail, RebaseWords }.Where(static part => part.Length > 0));
}
