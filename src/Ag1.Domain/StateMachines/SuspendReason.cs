namespace Ag1.Domain.StateMachines;

/// <summary>Why a session was suspended (design spec §7.3.5).</summary>
public enum SuspendReason
{
    /// <summary>Recovery found it active in an earlier writer epoch.</summary>
    EpochFenced = 0,

    /// <summary>The kernel violated one of its own invariants in this session.</summary>
    Bug,

    /// <summary>Stored data failed verification.</summary>
    Integrity,
}
