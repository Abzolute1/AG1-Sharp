using System.Text.Json;

namespace Ag1.Kernel.Review;

/// <summary>
/// One finding or one checked entry of a verdict (2026-12-10), as the reviewer gave it: the goal's words and where they stand, the
/// work's words and where they stand, the command when the work's words are a command's output, and for a finding how the two differ.
/// </summary>
internal sealed record VerdictEntry(string Requirement, string RequirementAt, string Evidence, string EvidenceAt, string? Command, string? Difference)
{
    /// <summary>Whether it is a finding: a departure of the work from the goal, which has a difference.</summary>
    public bool IsFinding => Difference is not null;

    /// <summary>The findings and the checked entries of a <c>verdict</c> call's arguments, which its schema has checked.</summary>
    public static (IReadOnlyList<VerdictEntry> Findings, IReadOnlyList<VerdictEntry> Checked) Read(JsonElement arguments) =>
        ([.. arguments.GetProperty("findings").EnumerateArray().Select(static entry => Of(entry, finding: true))],
         [.. arguments.GetProperty("checked").EnumerateArray().Select(static entry => Of(entry, finding: false))]);

    /// <summary>An entry as a stored verdict holds it.</summary>
    public static VerdictEntry Of(JsonElement entry, bool finding) => new(
        Text(entry, "requirement")!,
        Text(entry, "requirementAt")!,
        Text(entry, "evidence")!,
        Text(entry, "evidenceAt")!,
        Text(entry, "command"),
        finding ? Text(entry, "difference") ?? string.Empty : null);

    /// <summary>Writes the entry as an object of the verdict's own form.</summary>
    public void Write(Utf8JsonWriter writer, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStartObject();
        writer.WriteString("requirement", Requirement);
        writer.WriteString("requirementAt", RequirementAt);
        writer.WriteString("evidence", Evidence);
        writer.WriteString("evidenceAt", EvidenceAt);
        if (Command is not null)
        {
            writer.WriteString("command", Command);
        }

        if (Difference is not null)
        {
            writer.WriteString("difference", Difference);
        }

        if (reason is not null)
        {
            writer.WriteString("reason", reason);
        }

        writer.WriteEndObject();
    }

    private static string? Text(JsonElement entry, string name) =>
        entry.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
