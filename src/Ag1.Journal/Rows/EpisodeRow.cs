using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Rows;

/// <summary>A row of the <c>episodes</c> projection (design spec P4.4 contract 5, schema 6).</summary>
/// <param name="EpisodeId">The episode.</param>
/// <param name="SessionId">The session it brackets.</param>
/// <param name="Title">Its title.</param>
/// <param name="Open">Whether it is still open.</param>
/// <param name="Outcome">How it ended, once closed.</param>
/// <param name="Claims">What it established, as their canonical JSON array, once closed.</param>
/// <param name="ClaimCount">How many claims.</param>
/// <param name="FirstSeq">The first sequence number it covers, once closed.</param>
/// <param name="LastSeq">The last, once closed.</param>
/// <param name="OpenedSeq">The sequence number of its <c>episode.opened</c>.</param>
/// <param name="ClosedSeq">The sequence number of its <c>episode.closed</c>.</param>
public sealed record EpisodeRow(
    EpisodeId EpisodeId,
    SessionId SessionId,
    string Title,
    bool Open,
    EpisodeOutcome? Outcome,
    string? Claims,
    int ClaimCount,
    long? FirstSeq,
    long? LastSeq,
    Seq OpenedSeq,
    Seq? ClosedSeq);
