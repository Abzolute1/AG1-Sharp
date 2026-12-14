namespace Ag1.Contracts.Events;

/// <summary>
/// Base of every journal event payload. A payload is stored as the AG1-CJ1 canonical form of its source-generated
/// JSON, and each payload has exactly one byte representation (design spec §7.3.1).
/// </summary>
public abstract record EventPayload
{
    private protected EventPayload()
    {
    }
}
