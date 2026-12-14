namespace Ag1.Domain.Containment;

/// <summary>
/// Which AppContainer of a workspace a launch runs in, besides its tier (audit 2026-12-02, C1). Each tier of a workspace
/// has a container of its own, and the write tier's verifiers one more: a process can open, and so run code in, only
/// the processes of its own container, so no tier can act through a live process of another, and no command or
/// background job can reach into a verifier that is running.
/// </summary>
public enum ContainerRole
{
    /// <summary>The tier's own container: its tool host, its commands and its background jobs.</summary>
    Tier = 0,

    /// <summary>The verifiers' container; only the write tier has one.</summary>
    Verifier = 1,
}
