namespace Ag1.Contracts.Ipc;

/// <summary>
/// How much room Windows has left for new sandboxes (2026-12-03). Windows keeps one entry for every distinct sandbox that has run
/// since the user signed in, every program's together, and frees them, as far as measured, only at sign-out; when its table is
/// full, no new sandbox can start, so a folder not worked in since sign-in cannot run commands. A client shows <see cref="Detail"/> while the state is not
/// <see cref="HostSandboxStates.Ok"/>.
/// </summary>
/// <param name="State">One of <see cref="HostSandboxStates"/>.</param>
/// <param name="Entries">How many sandboxes have run in this sign-in, every program's; absent when Windows did not say.</param>
/// <param name="Own">How many of them are this AG1 Sharp's; absent when Windows did not say.</param>
/// <param name="WarnAt">From how many entries the state is <see cref="HostSandboxStates.Many"/>.</param>
/// <param name="Detail">What it means and what to do, for a person to read; absent while the state is <see cref="HostSandboxStates.Ok"/>.</param>
public sealed record HostSandboxesBody(string State, int? Entries, int? Own, int WarnAt, string? Detail = null);

/// <summary>The states of <see cref="HostSandboxesBody.State"/>.</summary>
public static class HostSandboxStates
{
    /// <summary>Room to spare, or Windows did not say.</summary>
    public const string Ok = "ok";

    /// <summary>Many sandboxes have run since the user signed in; signing out and in again frees them.</summary>
    public const string Many = "many";

    /// <summary>Windows refused a new sandbox since this Host started: a folder not worked in since sign-in cannot run commands until the user signs out and in.</summary>
    public const string Full = "full";
}
