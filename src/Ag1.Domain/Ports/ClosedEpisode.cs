using Ag1.Domain.Ids;

namespace Ag1.Domain.Ports;

/// <summary>A closed episode as retrieval reads it (P4.4 contract 5; plan revision 38, S4).</summary>
/// <param name="EpisodeId">The episode.</param>
/// <param name="Title">Its title.</param>
/// <param name="Outcome">How it ended, in the tool's word: completed, partial, failed or abandoned.</param>
/// <param name="ClaimsJson">Its claims, as the canonical JSON array the journal stores.</param>
/// <param name="ClosedSeq">The sequence number of its <c>episode.closed</c>; a later one is the newer.</param>
public sealed record ClosedEpisode(EpisodeId EpisodeId, string Title, string Outcome, string ClaimsJson, long ClosedSeq);
