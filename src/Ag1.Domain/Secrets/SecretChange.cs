using Ag1.Domain.Ids;

namespace Ag1.Domain.Secrets;

/// <summary>A vault change identified by the journal event that commits it. The record contains no secret value.</summary>
/// <param name="Id">The unique id reserved for this change before either store is touched.</param>
/// <param name="Kind">The kind of secret.</param>
/// <param name="Name">Its name within that kind.</param>
/// <param name="Fingerprint">The new fingerprint, or null for a deletion.</param>
public sealed record SecretChange(EventId Id, string Kind, string Name, string? Fingerprint);
