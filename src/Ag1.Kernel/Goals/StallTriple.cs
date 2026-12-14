using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// The stall triple of contract 12 (plan revision 44, design notes G7, R9): the <c>stat</c>
/// source revision, the digest of each pinned verifier's latest status, and the digest of durable progress. Reading,
/// searching and re-running an unchanged check change none of the three.
/// </summary>
/// <param name="Source">The source part.</param>
/// <param name="Verification">The verification part.</param>
/// <param name="Progress">The progress part.</param>
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Auto)]
internal readonly record struct StallTriple(Sha256Digest Source, Sha256Digest Verification, Sha256Digest Progress)
{
    /// <summary>The triple of <paramref name="record"/>'s goal now.</summary>
    public static async Task<StallTriple> OfAsync(SessionRecord record, GoalRecord goal, IToolHostClient host, CancellationToken cancellationToken)
    {
        Sha256Digest source = await SourceAsync(record, host, cancellationToken).ConfigureAwait(false);
        return new StallTriple(source, VerificationOf(record, goal), ProgressOf(record, goal));
    }

    /// <summary>
    /// The workspace's <c>stat</c> revision now, or the digest of <c>unavailable:</c> and the code when it cannot be
    /// read (R9): the triple's source part, and the repetition guard's target of a call with no file (plan revision 47, R12).
    /// </summary>
    public static async Task<Sha256Digest> SourceAsync(SessionRecord record, IToolHostClient host, CancellationToken cancellationToken)
    {
        try
        {
            return (await host.GetWorkspaceRevisionAsync(record.SessionId, record.WorkspaceId, WorkspaceRevisionMode.Stat, cancellationToken).ConfigureAwait(false)).Revision;
        }
        catch (Ag1Exception unavailable)
        {
            // A revision that cannot be read shows no progress, rather than a turn that cannot end (R9).
            return Sha256Digest.Compute(Encoding.UTF8.GetBytes("unavailable:" + unavailable.Code.Value));
        }
    }

    /// <summary>Each pinned verifier, in order of its id, with the status of its latest receipt in the goal, <c>None</c> before one.</summary>
    public static Sha256Digest VerificationOf(SessionRecord record, GoalRecord goal) => Digest(writer =>
    {
        writer.WriteStartArray();
        foreach (string verifier in goal.Started.Verifiers.Select(static pinned => pinned.VerifierId).Order(StringComparer.Ordinal))
        {
            VerificationRecorded? latest = record.Receipts.LastOrDefault(receipt => receipt.GoalId == goal.Id && string.Equals(receipt.VerifierId, verifier, StringComparison.Ordinal));
            writer.WriteStartObject();
            writer.WriteString("status", (latest?.Status ?? VerificationStatus.None).ToString());
            writer.WriteString("verifier", verifier);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    });

    /// <summary>
    /// The task-state entries and todo items with their statuses, each in order of id, and the set of what the goal's
    /// checks found (plan revision 58, finding A3): each receipt as its verifier, the digests of its program and its
    /// configuration, its status and the content revisions before and after it ran, without its id, its output or
    /// whether it was the baseline. A re-run of an unchanged check finds what an earlier run found, so it adds nothing
    /// to the set.
    /// </summary>
    public static Sha256Digest ProgressOf(SessionRecord record, GoalRecord goal) => Digest(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray("checks");
        foreach (string check in record.Receipts.Where(receipt => receipt.GoalId == goal.Id).Select(Outcome).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            writer.WriteRawValue(check);
        }

        writer.WriteEndArray();
        writer.WriteStartArray("entries");
        foreach (TaskEntry entry in record.Cognition.Entries.OrderBy(static entry => entry.Id.ToString(), StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("id", entry.Id.ToString());
            writer.WriteString("status", entry.Status.ToString());
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("todos");
        foreach (TodoItem item in record.Cognition.Todos.OrderBy(static item => item.Id.ToString(), StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            writer.WriteString("id", item.Id.ToString());
            writer.WriteString("status", item.Status.ToString());
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    });

    /// <summary>What one receipt found, as canonical JSON: the same text for every run of an unchanged check.</summary>
    private static string Outcome(VerificationRecorded receipt) => Encoding.UTF8.GetString(Canonical(writer =>
    {
        writer.WriteStartObject();
        writer.WriteString("argv", receipt.ArgvDigest.ToString());
        writer.WriteString("config", receipt.VerifierConfigDigest.ToString());
        writer.WriteString("sourceAfter", receipt.SourceRevisionAfter.ToString());
        writer.WriteString("sourceBefore", receipt.SourceRevisionBefore.ToString());
        writer.WriteString("status", receipt.Status.ToString());
        writer.WriteString("verifier", receipt.VerifierId);
        writer.WriteEndObject();
    }));

    private static Sha256Digest Digest(Action<Utf8JsonWriter> write) => Sha256Digest.Compute(Canonical(write));

    private static byte[] Canonical(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }

        return CanonicalJson.Canonicalize(buffer.ToArray());
    }
}
