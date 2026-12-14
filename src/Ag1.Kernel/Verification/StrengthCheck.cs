using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Verification;

/// <summary>
/// What the Kernel adds to a strength check (2026-12-10, the rigorous goal): the files the tool host may change, and the measured results
/// its receipt records. The tool host is sent the profile's protected globs, which no change touches (tests and configuration), and the
/// files the goal's own <c>write</c> and <c>edit</c> operations changed, from their tool receipts, so that it draws its changes from what this
/// goal wrote; a goal that changed files only through <c>shell</c> or another tool has none, and the changes are drawn from every source.
/// </summary>
internal static class StrengthCheck
{
    /// <summary>The most files of the goal's own writes sent; past this many the changes are drawn from every source.</summary>
    public const int MaxFocus = 2_000;

    /// <summary>Whether <paramref name="kind"/> is a strength check's.</summary>
    public static bool Is(string kind) => string.Equals(kind, Domain.Tools.VerifierKinds.Strength, StringComparison.Ordinal);

    /// <summary>
    /// The files the active goal's succeeded <c>write</c> and <c>edit</c> operations changed, each once in ordinal order; none outside a goal,
    /// when a receipt cannot be read, or when there are more than <see cref="MaxFocus"/>.
    /// </summary>
    public static async Task<IReadOnlyList<string>> GoalWritesAsync(SessionRecord record, Domain.Ports.IBlobStore blobs, CancellationToken cancellationToken)
    {
        if (record.ActiveGoal is not { } goal)
        {
            return [];
        }

        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (OperationRecord operation in goal.Operations.Select(record.FindOperation).OfType<OperationRecord>())
        {
            if (operation is not { Kind: "write" or "edit", State: OperationState.Succeeded, ResultDigest: { } digest })
            {
                continue;
            }

            try
            {
                ToolReceipt receipt = await ReceiptStore.LoadAsync(blobs, digest, cancellationToken).ConfigureAwait(false);
                if (receipt.Target is { Path.Length: > 0 } target)
                {
                    paths.Add(target.Path.Replace('\\', '/'));
                }
            }
            catch (Exception unread) when (unread is Ag1Exception or IOException or JsonException)
            {
                // A receipt that cannot be read names no file; the rest still do.
            }
        }

        return paths.Count <= MaxFocus ? [.. paths] : [];
    }

    /// <summary>The bundled skill that shows how to make tests notice the changes a strength check made (skills of 2026-12-10).</summary>
    public const string HelpSkill = "strengthen-tests";

    /// <summary>
    /// <see cref="HelpSkill"/> when the session's model is given it (installed, enabled and not withheld from the model), so that a failed
    /// check's result names it; null otherwise, and always for a session given no skills, such as a reviewer's.
    /// </summary>
    public static string? Skill(Skills.SkillShelf? shelf) =>
        shelf?.Listed.Any(static skill => string.Equals(skill.Name, HelpSkill, StringComparison.Ordinal)) == true ? HelpSkill : null;

    /// <summary>
    /// The members a strength check's host arguments add: <c>focus</c>, the goal's own files, <c>protect</c>, the globs no change touches, and,
    /// only when the session's model is given it, <c>skill</c>, which the result names when the tests miss changes.
    /// </summary>
    public static void WriteHostMembers(Utf8JsonWriter writer, IReadOnlyList<string> protectedGlobs, IReadOnlyList<string> focus, string? skill = null)
    {
        if (skill is not null)
        {
            writer.WriteString("skill", skill);
        }

        writer.WriteStartArray("focus");
        foreach (string path in focus)
        {
            writer.WriteStringValue(path);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("protect");
        foreach (string glob in protectedGlobs)
        {
            writer.WriteStringValue(glob);
        }

        writer.WriteEndArray();
    }

    /// <summary>
    /// What the tool host's result says the check measured, from its <c>strength</c> member; when that is missing or not well formed, nothing
    /// measured, which never passes.
    /// </summary>
    public static StrengthResults Results(JsonElement data)
    {
        try
        {
            if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("strength", out JsonElement strength) && strength.ValueKind == JsonValueKind.Object)
            {
                var results = new StrengthResults(
                    strength.GetProperty("caught").GetInt32(),
                    strength.GetProperty("changes").GetInt32(),
                    strength.GetProperty("sites").GetInt32(),
                    [.. strength.GetProperty("survivors").EnumerateArray().Select(static survivor => new StrengthSurvivor(
                        survivor.GetProperty("path").GetString()!,
                        survivor.GetProperty("line").GetInt32(),
                        survivor.GetProperty("before").GetString()!,
                        survivor.GetProperty("after").GetString()!))]);
                if (results.IsWellFormed())
                {
                    return results;
                }
            }
        }
        catch (Exception malformed) when (malformed is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            // A result the tool host did not write as it should measured nothing the receipt can stand on.
        }

        return new StrengthResults(0, 0, 0, []);
    }

    /// <summary>The status a strength receipt records: a run's status, except that a pass whose results fall short of the bar is a failure.</summary>
    public static VerificationStatus Status(VerificationStatus run, StrengthResults results) =>
        run == VerificationStatus.Passed && !results.Meets() ? VerificationStatus.Failed : run;
}
