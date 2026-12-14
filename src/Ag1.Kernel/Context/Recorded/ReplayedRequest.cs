using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>One model request of a session as the journal recorded it.</summary>
/// <param name="TurnId">The turn.</param>
/// <param name="Number">The number of the request within the turn.</param>
/// <param name="Digest">The digest the journal holds for it.</param>
/// <param name="Request">
/// The request, put together from stored bytes; null for a request that was made before its parts were
/// recorded (journal schema 3), which cannot be put together again.
/// </param>
internal sealed record ReplayedRequest(TurnId TurnId, int Number, Sha256Digest Digest, ModelRequest? Request);
