namespace Ag1.Domain.GitHub;

/// <summary>
/// What waiting for a commit's checks came to (GitHub stage 2): the last reads of its combined status and its check runs, and whether they
/// had all finished before the time allowed ran out.
/// </summary>
/// <param name="Settled">Whether every status and check run had finished.</param>
/// <param name="Statuses">The last read of the commit's combined status.</param>
/// <param name="Checks">The last read of its check runs.</param>
/// <param name="Reads">How many times the two were read.</param>
/// <param name="Waited">How long the wait lasted.</param>
public sealed record GitHubChecksWait(bool Settled, GitHubResponse Statuses, GitHubResponse Checks, int Reads, TimeSpan Waited);
