using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Canonical;
using Ag1.Journal.Rows;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Projection;

/// <summary>
/// Projection rules for the <c>episode.*</c> events (design spec P4.4 contract 5; plan revision 35,
/// design notes D5): one open episode per session; it closes once, with one of four outcomes,
/// at most 20 claims under the kind and provenance rules of task state, and a range inside its own events; a
/// completed episode cites at least one receipt that passed, also when task state is empty.
/// </summary>
internal static class EpisodeRules
{
    /// <summary>The most claims an episode closes with.</summary>
    public const int MaxClaims = 20;

    /// <summary>The longest title, in UTF-16 units.</summary>
    public const int MaxTitle = 200;

    public static void Apply(EventPayload payload, SessionRow session, in EventContext context, JournalTables tables)
    {
        SessionRules.RequireActive(session, "The episodes of");
        switch (payload)
        {
            case EpisodeOpened opened:
                Open(opened, session, context, tables);
                break;
            case EpisodeClosed closed:
                Close(closed, session, context, tables);
                break;
        }
    }

    private static void Open(EpisodeOpened opened, SessionRow session, in EventContext context, JournalTables tables)
    {
        if (tables.Episodes.Find(opened.EpisodeId) is not null)
        {
            throw Reject.AlreadyExists($"Episode {opened.EpisodeId}");
        }

        if (opened.Title.Length is 0 or > MaxTitle)
        {
            throw Reject.InvalidPayload($"An episode's title is 1 to {MaxTitle} UTF-16 units.");
        }

        if (tables.Episodes.FindOpen(session.SessionId) is { } open)
        {
            throw Reject.Precondition($"Session {session.SessionId} already has the open episode {open.EpisodeId}; one is open at most.");
        }

        tables.Episodes.Write(new EpisodeRow(opened.EpisodeId, session.SessionId, opened.Title, Open: true, null, null, 0, null, null, context.Seq, null));
    }

    private static void Close(EpisodeClosed closed, SessionRow session, in EventContext context, JournalTables tables)
    {
        EpisodeRow episode = tables.Episodes.Find(closed.EpisodeId) is { } found && found.SessionId == session.SessionId
            ? found
            : throw Reject.NotFound($"Episode {closed.EpisodeId} of session {session.SessionId}");
        if (!episode.Open)
        {
            throw Reject.Precondition($"Episode {closed.EpisodeId} is closed already; an episode closes once.");
        }

        if (closed.Outcome == EpisodeOutcome.None || closed.Claims.Count > MaxClaims)
        {
            throw Reject.InvalidPayload($"An episode closes with one of the four outcomes and at most {MaxClaims} claims.");
        }

        if (closed.FirstSeq < episode.OpenedSeq.Value || closed.LastSeq < closed.FirstSeq || closed.LastSeq >= context.Seq.Value)
        {
            throw Reject.InvalidPayload($"The range of episode {closed.EpisodeId} lies inside its own events, from {episode.OpenedSeq.Value}.");
        }

        foreach (EpisodeClaim claim in closed.Claims)
        {
            TaskStateRules.RequireClaim(claim.Kind, claim.Statement, claim.Sources, claim.Confidence, session, tables);
        }

        if (closed.Outcome == EpisodeOutcome.Completed
            && !closed.Claims.Any(claim => claim.Sources.Any(source => References.IsPassedReceipt(source, session, tables))))
        {
            throw Reject.Precondition($"Episode {closed.EpisodeId} is completed only with a verify: source whose receipt passed.");
        }

        tables.Episodes.Write(episode with
        {
            Open = false,
            Outcome = closed.Outcome,
            Claims = Canonical(closed.Claims),
            ClaimCount = closed.Claims.Count,
            FirstSeq = closed.FirstSeq,
            LastSeq = closed.LastSeq,
            ClosedSeq = context.Seq,
        });
    }

    /// <summary>The canonical JSON array of the claims, as the projection stores them for retrieval.</summary>
    private static string Canonical(IReadOnlyList<EpisodeClaim> claims)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (EpisodeClaim claim in claims)
            {
                writer.WriteStartObject();
                if (claim.Confidence is { } confidence)
                {
                    writer.WriteString("confidence", confidence.ToString());
                }

                writer.WriteString("kind", claim.Kind.ToString());
                writer.WriteStartArray("sources");
                foreach (string source in claim.Sources)
                {
                    writer.WriteStringValue(source);
                }

                writer.WriteEndArray();
                writer.WriteString("statement", claim.Statement);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
        }

        return Encoding.UTF8.GetString(CanonicalJson.Canonicalize(buffer.ToArray()));
    }
}
