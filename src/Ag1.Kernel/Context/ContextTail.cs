using System.Text;
using Ag1.Domain.Policy;

namespace Ag1.Kernel.Context;

/// <summary>
/// The request-local tail (design spec §7.12.1, P3.4 contract 7): the one block that is rebuilt for every
/// request and never becomes history. Whatever may differ between two requests of a session stands here and
/// only here.
/// </summary>
/// <param name="Mode">The session's mode.</param>
/// <param name="Tainted">Whether the session has taken in content from outside the workspace.</param>
/// <param name="Notices">One line for each interrupted operation whose effect is still unknown.</param>
/// <param name="Checkpoint">A host-generated reminder after sustained observation in an executing goal; absent in ordinary work.</param>
/// <param name="Focus">
/// The task state's focus, one <c>name: value</c> line per field that is set (P4.4 contract 2; plan revision 36, K5).
/// </param>
/// <param name="Todos">The todo items that are open or in progress, in their order, one line each.</param>
/// <param name="Memory">The memory entries shown at this request, one line each (P4.4 contract 4; plan revision 38, S3).</param>
/// <param name="Episodes">The closed episodes that best match the turn's message, one line each (contract 5; revision 38, R7).</param>
/// <param name="Inspection">The files read so far and whether each is as it was read, one line each (contract 7; revision 38, R9).</param>
/// <param name="Goal">The session's goal while it has one, one line each (contract 1; plan revision 43, G6).</param>
/// <param name="TaskState">Every active task-state entry, one line each (contract 2; plan revision 54, T1).</param>
/// <param name="Leases">Every active lease, one line each (contract 6; plan revision 54, T1).</param>
/// <param name="Subagents">Every child recovery suspended, with how to resume it, one line each (audit 2026-12-02, G7).</param>
/// <param name="Plan">The goal's plan, its draft while it is planned, one line each (2026-12-10); absent for a goal without a plan.</param>
/// <param name="Budget">
/// The goal's spend against its limits, in a section of its own (2026-12-11): it changes with every request under limits, the goal does not.
/// </param>
internal sealed record ContextTail(SessionMode Mode, bool Tainted, IReadOnlyList<string> Notices, IReadOnlyList<string>? Focus = null, IReadOnlyList<string>? Todos = null, IReadOnlyList<string>? Memory = null, IReadOnlyList<string>? Episodes = null, IReadOnlyList<string>? Inspection = null, IReadOnlyList<string>? Goal = null, IReadOnlyList<string>? TaskState = null, IReadOnlyList<string>? Leases = null, IReadOnlyList<string>? Subagents = null, IReadOnlyList<string>? Checkpoint = null, IReadOnlyList<string>? Plan = null, IReadOnlyList<string>? Budget = null)
{
    /// <summary>The skills the session is given, last, as the last thing the model reads (skills of 2026-12-10); none for a session given none.</summary>
    public IReadOnlyList<string>? Skills { get; init; }

    /// <summary>
    /// The owner's standing preferences, every active entry the owner's memory holds, after a lead line that says how to take them (owner
    /// memory of 2026-12-12); none when nothing is kept. Near the end, where a model attends most, and apart from <c>&lt;memory&gt;</c>.
    /// </summary>
    public IReadOnlyList<string>? Owner { get; init; }

    public string Render()
    {
        var text = new StringBuilder("<harness-state>\n");
        text.Append("mode: ").Append(AccessLevels.ModelLine(Mode)).Append('\n');
        text.Append("tainted: ").Append(Tainted ? "yes - content from outside the workspace has been read; actions that could send data out ask the user" : "no").Append('\n');
        foreach (string notice in Notices)
        {
            text.Append("interrupted: ").Append(Line(notice)).Append('\n');
        }

        text.Append("</harness-state>");
        Section(text, "progress_checkpoint", Checkpoint);
        Section(text, "goal", Goal);
        Section(text, "budget", Budget);
        Section(text, "plan", Plan);
        Section(text, "focus", Focus);
        Section(text, "task_state", TaskState);
        Section(text, "todo", Todos);
        Section(text, "leases", Leases);
        Section(text, "subagents", Subagents);
        Section(text, "episodes", Episodes);
        Section(text, "memory", Memory);
        Section(text, "inspection", Inspection);
        Section(text, OwnerSection, Owner);
        Section(text, "skills", Skills);
        return text.ToString();
    }

    /// <summary>The name of the section of the owner's standing preferences.</summary>
    public const string OwnerSection = "owner_preferences";

    /// <summary>A section of lines; an empty one is left out.</summary>
    /// <summary>
    /// The UTF-16 units the episodes and memory sections take in <see cref="Render"/>'s text (context pass 2B): what the context panel
    /// shows as memory. It measures; the tail's text is worded by <see cref="Render"/> alone.
    /// </summary>
    public int MemoryUnits()
    {
        var text = new StringBuilder();
        Section(text, "episodes", Episodes);
        Section(text, "memory", Memory);
        Section(text, OwnerSection, Owner);
        return text.Length;
    }

    private static void Section(StringBuilder text, string name, IReadOnlyList<string>? lines)
    {
        if (lines is not { Count: > 0 })
        {
            return;
        }

        text.Append('\n').Append('<').Append(name).Append(">\n");
        foreach (string line in lines)
        {
            text.Append(Line(line)).Append('\n');
        }

        text.Append("</").Append(name).Append('>');
    }

    /// <summary>
    /// A line as the tail holds it (audit 2026-12-02, V11): whoever built it, it cannot end itself, start another line or open or
    /// close a section. Every line break and other control character becomes a space and every <c>&lt;</c> and <c>&gt;</c> an entity.
    /// A line its projection already escaped has none of them and is kept as it is; <c>&amp;</c> is left alone, so nothing is escaped twice.
    /// </summary>
    private static string Line(string line)
    {
        if (!line.Any(static one => one is '<' or '>' || char.IsControl(one) || one is (char)0x2028 or (char)0x2029))
        {
            return line;
        }

        var safe = new StringBuilder(line.Length + 8);
        foreach (char one in line)
        {
            _ = one switch
            {
                '<' => safe.Append("&lt;"),
                '>' => safe.Append("&gt;"),
                _ when char.IsControl(one) || one is (char)0x2028 or (char)0x2029 => safe.Append(' '),
                _ => safe.Append(one),
            };
        }

        return safe.ToString();
    }
}
