using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>The stored message that stands in a reduced message's place.</summary>
/// <param name="Rung">The rung the message is at.</param>
/// <param name="Message">The message, read back from the blob store.</param>
/// <param name="Digest">The digest it is stored under.</param>
/// <param name="Bytes">The size of its canonical JSON.</param>
internal sealed record StoredForm(Rung Rung, ModelMessage Message, Sha256Digest Digest, int Bytes);
