using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>A marker of the request that was compiled last, read back from the blob store.</summary>
/// <param name="Record">The marker as it was recorded.</param>
/// <param name="Message">The marker's message.</param>
/// <param name="Bytes">The size of its canonical JSON.</param>
internal sealed record StoredMarker(MarkerRecord Record, ModelMessage Message, int Bytes);
