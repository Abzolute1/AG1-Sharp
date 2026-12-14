namespace Ag1.Domain.Containment;

/// <summary>
/// What the operating system says about the token and job of a suspended child, read before it runs
/// (design spec §7.8 step 6).
/// </summary>
/// <param name="IsAppContainer">Whether the token is an AppContainer token.</param>
/// <param name="ContainerSid">The AppContainer SID in string form; null when the token is not an AppContainer token.</param>
/// <param name="CapabilitySids">The capability SIDs of the token in string form, in ordinal order.</param>
/// <param name="InJob">Whether the process is in the job created for it.</param>
/// <param name="IsElevated">Whether the token is elevated. Never true for a contained process.</param>
public sealed record TokenFacts(
    bool IsAppContainer,
    string? ContainerSid,
    IReadOnlyList<string> CapabilitySids,
    bool InJob,
    bool IsElevated);
