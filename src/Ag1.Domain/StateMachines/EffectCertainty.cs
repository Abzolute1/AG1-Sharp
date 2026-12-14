namespace Ag1.Domain.StateMachines;

/// <summary>
/// What is known about an operation's side effect. Tracked separately from its state: an interrupted operation
/// is terminal, yet whether it changed anything may still be unknown (design spec §7.3.5).
/// </summary>
public enum EffectCertainty
{
    /// <summary>Nothing was changed.</summary>
    None = 0,

    /// <summary>The effect happened.</summary>
    Committed,

    /// <summary>The request may or may not have taken effect.</summary>
    Unknown,
}
