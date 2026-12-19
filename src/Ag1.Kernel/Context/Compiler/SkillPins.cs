using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Skills;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>
/// What keeps a loaded skill in view (skills of 2026-12-10): a skill is instructions for the work under way, so a turn should not lose it
/// to the ladder while it fits its share of the target, an eighth. A skill read still in view is <em>pinned</em>: no stub, eviction or
/// pruning takes it (R1 to R5), newest first while the share holds. When the turn that holds a skill is archived or summarised (R6, R7), the
/// skill is not leased back into the middle of the history: its frame is re-attached right after the marker that stands for what left,
/// newest first while the share holds, and every one that does not fit is named with how to read it again. What is re-attached is made
/// from the archived messages alone, so it changes only when the marker does. A skill result reduced anyway says how to read it again.
/// </summary>
internal static class SkillPins
{
    /// <summary>What the re-attached skills are introduced with.</summary>
    public const string Lead =
        "Skills you were given earlier in this session, kept in view because the messages that held them were archived or summarised; they are as you were given them.";

    /// <summary>What a skill result's frame starts with: only the skill's own frame is given outside an envelope.</summary>
    private const string Opening = "<skill name=\"";

    private const string Closing = "</skill>";

    /// <summary>The tokens the pinned and re-attached skills may take of the target.</summary>
    public static int Share(CompileOptions options) => options.Budget.Target / SkillBudgets.PinShare;

    /// <summary>Whether <paramref name="item"/> is the result of a skill read that succeeded.</summary>
    public static bool IsSkill(BranchItem item) =>
        item is ResultItem { IsError: false } result && result.Message.Content.StartsWith(Opening, StringComparison.Ordinal);

    /// <summary>
    /// Pins the skill results in view, newest first, while they fit what the share leaves after the skills already re-attached.
    /// </summary>
    public static void Mark(Slot[] slots, CompileOptions options)
    {
        int left = Share(options) - Reattached(slots, options, static slot => slot.InitialRung >= Rung.SegmentArchived).Tokens;
        for (int index = slots.Length - 1; index >= 0 && left > 0; index--)
        {
            Slot slot = slots[index];
            if (slot.Rung >= Rung.SegmentArchived || !IsSkill(slot.Item))
            {
                continue;
            }

            int cost = ContextCompiler.AsWritten(slot, options);
            if (cost <= left)
            {
                slot.Pinned = true;
                left -= cost;
            }
        }
    }

    /// <summary>The tokens re-attaching the skills of <paramref name="slots"/> that would be archived or summarised costs.</summary>
    public static int CostIf(Slot[] slots, CompileOptions options, Func<Slot, bool> gone) => Reattached(slots, options, gone).Tokens;

    /// <summary>The message of the skills re-attached after the archive's or the summary's marker; null when there is none.</summary>
    public static (UserMessage? Message, int Tokens) Reattached(Slot[] slots, CompileOptions options) =>
        Reattached(slots, options, static slot => slot.Rung >= Rung.SegmentArchived);

    /// <summary>For a skill result reduced to make room: the stub that says how to read it again; null for any other result.</summary>
    public static string? StubOf(ResultItem result) =>
        IsSkill(result) && Path(result.Message.Content) is { } path
            ? $"[the skill {path} you read here was taken out of view to make room; if you still need it, read it again with read {{\"path\":\"skill:{path}\"}}]\n"
            : null;

    private static (UserMessage? Message, int Tokens) Reattached(Slot[] slots, CompileOptions options, Func<Slot, bool> gone)
    {
        var frames = new List<string>();
        var released = new List<string>();
        int left = Share(options);
        for (int index = slots.Length - 1; index >= 0; index--)
        {
            Slot slot = slots[index];
            if (!gone(slot) || FramesOf(slot.Item, options.Boundary) is not { } pending)
            {
                continue;
            }

            for (int at = pending.Count - 1; at >= 0; at--)
            {
                string frame = pending[at];
                int cost = options.Budget.EstimateTokens(frame.Length + 2);
                if (cost <= left)
                {
                    frames.Add(frame);
                    left -= cost;
                }
                else if (Path(frame) is { } path && !released.Contains(path, StringComparer.Ordinal))
                {
                    released.Add(path);
                }
            }
        }

        if (frames.Count == 0 && released.Count == 0)
        {
            return (null, 0);
        }

        var text = new StringBuilder(Lead);
        for (int at = frames.Count - 1; at >= 0; at--)
        {
            text.Append("\n\n").Append(frames[at]);
        }

        foreach (string path in released)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n\n[the skill {path} was taken out of view to make room; if you still need it, read it again with read {{\"path\":\"skill:{path}\"}}]");
        }

        return (Projector.SkillsKept(text.ToString()), options.Budget.EstimateTokens(text.Length));
    }

    /// <summary>
    /// The skill frames <paramref name="item"/> holds: a skill result's, or those the owner invoked in a prompt, outside every envelope of
    /// the session's <paramref name="boundary"/>, so that nothing an attached file holds is taken for one.
    /// </summary>
    private static List<string>? FramesOf(BranchItem item, string boundary)
    {
        if (IsSkill(item))
        {
            return [((ResultItem)item).Message.Content];
        }

        // A normal prompt has no skill frame. Check the required prefix before allocating
        // a collection or constructing the end of the untrusted-data envelope.
        return item is UserItem user && user.Message.Text.Contains("\n" + Opening, StringComparison.Ordinal)
            ? Invoked(user.Message.Text, boundary)
            : null;
    }

    private static List<string> Invoked(string text, string boundary)
    {
        var frames = new List<string>();
        string envelopeEnd = $"</untrusted boundary=\"{boundary}\">";
        int at = 0;
        while (at < text.Length)
        {
            int frame = text.IndexOf("\n" + Opening, at, StringComparison.Ordinal);
            int envelope = text.IndexOf("<untrusted ", at, StringComparison.Ordinal);
            if (frame < 0)
            {
                break;
            }

            if (envelope >= 0 && envelope < frame)
            {
                int end = text.IndexOf(envelopeEnd, envelope, StringComparison.Ordinal);
                at = end < 0 ? text.Length : end + envelopeEnd.Length;
                continue;
            }

            int close = text.IndexOf(Closing, frame, StringComparison.Ordinal);
            if (close < 0)
            {
                break;
            }

            frames.Add(text[(frame + 1)..(close + Closing.Length)]);
            at = close + Closing.Length;
        }

        return frames;
    }

    /// <summary>The path a read of the skill in <paramref name="frame"/> takes: <c>name</c> or <c>name/file</c>.</summary>
    private static string? Path(string frame)
    {
        if (!frame.StartsWith(Opening, StringComparison.Ordinal))
        {
            return null;
        }

        int end = frame.IndexOf('"', Opening.Length);
        string name = end < 0 ? string.Empty : frame[Opening.Length..end];
        if (!SkillName.IsValid(name))
        {
            return null;
        }

        int header = frame.IndexOf('>', StringComparison.Ordinal);
        const string FileAttribute = " file=\"";
        int file = frame.IndexOf(FileAttribute, end, StringComparison.Ordinal);
        if (file < 0 || file > header)
        {
            return name;
        }

        int fileEnd = frame.IndexOf('"', file + FileAttribute.Length);
        return fileEnd < 0 ? name : name + "/" + frame[(file + FileAttribute.Length)..fileEnd];
    }
}
