using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;

namespace Ag1.Host.Events;

/// <summary>
/// The files one turn changed (plan revision 81, design notes C26), gathered from its calls' receipts in
/// order: a receipt whose effect is <c>Committed</c> and that names a target is a change of that path; one that names none,
/// of a tool that changes the workspace, is a command whose changes are not tracked. It derives, never decides.
/// </summary>
internal sealed class TurnChanges
{
    private readonly List<string> _order = [];
    private readonly Dictionary<string, PathChange> _byPath = new(StringComparer.Ordinal);

    /// <summary>How many calls changed the workspace without naming a file.</summary>
    public int Commands { get; private set; }

    /// <summary>Takes in one call's receipt; <paramref name="diff"/> is the text of its diff stream, null when none was read.</summary>
    /// <param name="receipt">The receipt.</param>
    /// <param name="mutatesWorkspace">Whether the catalog says the receipt's tool changes the workspace.</param>
    /// <param name="diff">Its diff, or null.</param>
    public void Add(ToolReceipt receipt, bool mutatesWorkspace, string? diff)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.Effect != EffectCertainty.Committed)
        {
            return;
        }

        if (receipt.Target is not { } target)
        {
            Commands += mutatesWorkspace ? 1 : 0;
            return;
        }

        (int Added, int Removed)? lines = diff is null ? null : Count(diff);
        if (!_byPath.TryGetValue(target.Path, out PathChange? change))
        {
            _order.Add(target.Path);
            _byPath[target.Path] = new PathChange(target.Before, target.After, receipt.Error is not null, 1, lines);
            return;
        }

        _byPath[target.Path] = change with
        {
            After = target.After,
            Uncertain = change.Uncertain || receipt.Error is not null,
            Count = change.Count + 1,
            Lines = change.Lines is { } sum && lines is { } more ? (sum.Added + more.Added, sum.Removed + more.Removed) : null,
        };
    }

    /// <summary>Whether the turn changed a file or ran a command that can.</summary>
    public bool Any => _order.Count > 0 || Commands > 0;

    /// <summary>The turn's body with its changes, at most <see cref="ConversationLimits.MaxChanges"/> of them.</summary>
    public ConversationTurnBody Onto(ConversationTurnBody turn)
    {
        ArgumentNullException.ThrowIfNull(turn);
        if (!Any)
        {
            return turn;
        }

        IReadOnlyList<ConversationChangeBody> changes = [.. _order.Take(ConversationLimits.MaxChanges).Select(path => Body(path, _byPath[path]))];
        int more = _order.Count - changes.Count;
        return turn with { Changes = changes.Count == 0 ? null : changes, MoreChanges = more > 0 ? more : null, Commands = Commands > 0 ? Commands : null };
    }

    /// <summary>
    /// The lines a unified diff adds and removes. Its two header lines, the first two, are not counted; an added line that
    /// itself begins with <c>++ </c> is.
    /// </summary>
    internal static (int Added, int Removed) Count(string diff)
    {
        int added = 0;
        int removed = 0;
        string[] lines = diff.Split('\n');
        int first = lines.Length > 1 && lines[0].StartsWith("--- ", StringComparison.Ordinal) && lines[1].StartsWith("+++ ", StringComparison.Ordinal) ? 2 : 0;
        foreach (string line in lines.AsSpan(first))
        {
            added += line.StartsWith('+') ? 1 : 0;
            removed += line.StartsWith('-') ? 1 : 0;
        }

        return (added, removed);
    }

    /// <summary>What a path's changes amount to, from the digest before the first and after the last.</summary>
    internal static string KindOf(Sha256Digest? before, Sha256Digest? after, bool uncertain) => (before, after) switch
    {
        _ when uncertain => ChangeKinds.Uncertain,
        (null, null) => ChangeKinds.Unchanged,
        (null, _) => ChangeKinds.Created,
        (_, null) => ChangeKinds.Deleted,
        _ when before == after => ChangeKinds.Unchanged,
        _ => ChangeKinds.Modified,
    };

    private static ConversationChangeBody Body(string path, PathChange change) =>
        new(path, KindOf(change.Before, change.After, change.Uncertain), change.Count, change.Lines?.Added, change.Lines?.Removed);

    private sealed record PathChange(Sha256Digest? Before, Sha256Digest? After, bool Uncertain, int Count, (int Added, int Removed)? Lines);
}
