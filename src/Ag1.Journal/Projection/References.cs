using System.Text;
using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Ids;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// The references of design spec P4.4 contract 3 (SI-13), as far as the journal can resolve them. A <c>file:</c>
/// reference is checked by its form here and by its content by the Host, which re-hashes the file before the event
/// is built; every other form names a row of this session. An unresolvable reference refuses the event.
/// </summary>
internal static class References
{
    private const string FilePrefix = "file:";
    private const string DigestMark = "@sha256:";
    private const int MaxPathLength = 1_024;
    private const int DigestHexLength = 64;

    /// <summary>
    /// What a refusal tells the model about the forms that resolve: a live run of 2026-12-04 cited a file by a short digest
    /// without the <c>sha256:</c> mark and was told only that the reference did not resolve.
    /// </summary>
    private const string Forms = "Cite a file as file:<path>@sha256:<64 hex> from its last read, or an artifact:, receipt:, verify: or episode: id of this session.";

    /// <summary>Refuses the event unless <paramref name="reference"/> resolves in <paramref name="session"/>.</summary>
    public static void Require(string reference, SessionRow session, JournalTables tables)
    {
        if (!Resolves(reference, session, tables))
        {
            throw Reject.InvalidPayload($"The reference '{Shown(reference)}' does not resolve in session {session.SessionId}. {Forms}");
        }
    }

    /// <summary>Whether <paramref name="reference"/> is a <c>verify:</c> reference to a receipt of the session that passed.</summary>
    public static bool IsPassedReceipt(string reference, SessionRow session, JournalTables tables) =>
        reference.StartsWith("verify:", StringComparison.Ordinal)
        && VerificationId.TryParse(reference["verify:".Length..], out VerificationId receipt)
        && tables.Receipts.Find(receipt) is { } found
        && found.SessionId == session.SessionId
        && found.Status == Contracts.Events.VerificationStatus.Passed;

    /// <summary>The canonical JSON array of <paramref name="references"/>, as a projection stores it.</summary>
    public static string Canonical(IReadOnlyList<string> references)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (string reference in references)
            {
                writer.WriteStringValue(reference);
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(CanonicalJson.Canonicalize(buffer.ToArray()));
    }

    /// <summary>Whether <paramref name="reference"/> resolves in <paramref name="session"/>.</summary>
    public static bool Resolves(string reference, SessionRow session, JournalTables tables)
    {
        int colon = reference.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
        {
            return false;
        }

        string target = reference[(colon + 1)..];
        return reference[..colon] switch
        {
            "file" => IsFile(reference),
            "artifact" => ArtifactId.TryParse(target, out ArtifactId artifact) && tables.Artifacts.Find(artifact)?.SessionId == session.SessionId,
            "receipt" => OperationId.TryParse(target, out OperationId operation)
                && tables.Operations.Find(operation) is { } row && row.SessionId == session.SessionId && row.ResultDigest is not null,
            "verify" => VerificationId.TryParse(target, out VerificationId receipt) && tables.Receipts.Find(receipt)?.SessionId == session.SessionId,
            "episode" => EpisodeId.TryParse(target, out EpisodeId episode) && tables.Episodes.Find(episode)?.SessionId == session.SessionId,
            _ => false,
        };
    }

    /// <summary><c>file:&lt;relative path&gt;@sha256:&lt;64 lower-case hex&gt;</c>, the path relative and without a <c>..</c> component.</summary>
    private static bool IsFile(string reference)
    {
        int mark = reference.LastIndexOf(DigestMark, StringComparison.Ordinal);
        if (mark <= FilePrefix.Length)
        {
            return false;
        }

        string path = reference[FilePrefix.Length..mark];
        string hex = reference[(mark + DigestMark.Length)..];
        return path.Length <= MaxPathLength
            && hex.Length == DigestHexLength
            && hex.All(static c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f')
            && !path.Any(static c => char.IsControl(c) || c is ':' or '\\')
            && path[0] != '/'
            && !path.Split('/').Any(static part => part.Length == 0 || part is "." or "..");
    }

    private static string Shown(string reference) => reference.Length <= 120 ? reference : reference[..120] + "…";
}
