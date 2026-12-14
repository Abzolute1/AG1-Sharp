using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>One recorded message of a conversation, read back from the blob store.</summary>
/// <param name="Seq">Its position in the conversation.</param>
/// <param name="Message">The message as it was written.</param>
/// <param name="Digest">The digest it is stored under.</param>
/// <param name="Bytes">The size of its canonical JSON.</param>
/// <param name="Reduced">What stands in its place under the ledger, when something does.</param>
/// <param name="Artifacts">The artifacts recorded for it.</param>
internal sealed record StoredMessage(long Seq, ModelMessage Message, Sha256Digest Digest, int Bytes, StoredForm? Reduced, IReadOnlyList<StoredArtifact> Artifacts);
