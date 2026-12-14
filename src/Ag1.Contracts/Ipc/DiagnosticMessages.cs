using Ag1.Domain.Ids;

namespace Ag1.Contracts.Ipc;

/// <summary>The response of <c>host.logs</c> (audit 2026-12-02, P4).</summary>
/// <param name="Folder">The full path of the folder the Host writes <c>host.log</c> in, and <c>last-start-error.txt</c> when a start fails.</param>
public sealed record HostLogsBody(string Folder);

/// <summary>The event <c>turn.retry</c> (audit 2026-12-02, P13): the answer shown so far for the turn's current request is withdrawn.</summary>
/// <param name="SessionId">The session.</param>
/// <param name="TurnId">The turn.</param>
/// <param name="Attempt">The attempt that follows, counted from 1: 2 for the first retry.</param>
/// <param name="DelayMs">How long the Host waits before it sends the request again, in milliseconds.</param>
public sealed record TurnRetryBody(SessionId SessionId, TurnId TurnId, int Attempt, long DelayMs);
