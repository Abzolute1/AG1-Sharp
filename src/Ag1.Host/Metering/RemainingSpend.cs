using Ag1.Domain.Ids;

namespace Ag1.Host.Metering;

/// <summary>The amount left in each applicable limit, from recorded costs. Null means no such limit.</summary>
internal readonly record struct RemainingSpend(SessionId? Root = null, long? Session = null, long? Day = null, string? Refusal = null);
