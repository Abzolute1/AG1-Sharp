using System.Globalization;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Containment;

/// <summary>
/// The capability and AppContainer profile names (design spec §6.3). The operating system derives the SIDs
/// from these names, so they must never change for a given workspace or session.
/// </summary>
public static class CapabilityNames
{
    /// <summary>Read and execute on granted toolchain directories; shared by every tier.</summary>
    public const string Toolchain = "ag1s.toolchain.r";

    /// <summary>
    /// Reading the attributes of, and passing through, the folders above a workspace, a toolchain and the data root that the
    /// user owns (audit 2026-12-02, W): one non-inheriting entry for it on each such folder, which neither lists the folder
    /// nor reads a file in it. Every tier holds it; without it Node cannot run a script file, <c>git init</c> fails and
    /// <c>cmd</c> cannot change into the workspace. The volume root and the profiles folder, which no user may change, stay
    /// closed to it (measured 2026-12-03); Windows' own capabilities for isolated applications that have entries there
    /// (<c>isolatedWin32-volumeRootMinimal</c> and its kin) are refused in an AppContainer token (<c>CreateProcess</c> fails
    /// with error 87).
    /// </summary>
    public const string Traverse = "ag1s.traverse";

    /// <summary>The longest name the operating system accepts for an AppContainer profile.</summary>
    public const int MaxProfileNameLength = 64;

    /// <summary>The prefix of every name this product registers with the operating system.</summary>
    public const string Prefix = "ag1s.";

    private static readonly System.Buffers.SearchValues<char> LowerHex = System.Buffers.SearchValues.Create("0123456789abcdef");

    /// <summary>
    /// The name a workspace's grant records as its profile: <c>ag1s.ws.&lt;workspaceId32&gt;</c>. Until audit 2026-12-02 (C1) it
    /// was the one profile every tier ran in, and until 2026-12-03 the stem of the workspace's container profiles
    /// (<see cref="LegacyContainerProfiles"/>); such profiles left from then are deleted at the workspace's next launch. It is
    /// still the stem of the workspace's capabilities, which stay per grant.
    /// </summary>
    public static string Profile(WorkspaceId workspaceId) => "ag1s.ws." + Hex(workspaceId.Value);

    /// <summary>The prefix of every container stem: <c>ag1s.ct.</c> and 32 lowercase hexadecimal digits (<see cref="ContainerStem"/>).</summary>
    public const string ContainerPrefix = "ag1s.ct.";

    /// <summary>
    /// The stem of a set of container profiles: <c>ag1s.ct.&lt;key32&gt;</c>. Which key a grant's containers have is the
    /// business of <see cref="IContainerNames"/>; the installed Host derives it from the granted folder
    /// (<see cref="FolderContainers"/>), so that granting the same folder again starts no new container (2026-12-03).
    /// </summary>
    public static string ContainerStem(UInt128 key) => ContainerPrefix + Hex(key);

    /// <summary>Whether <paramref name="stem"/> is a container stem as <see cref="ContainerStem"/> makes them.</summary>
    public static bool IsContainerStem(string? stem) =>
        stem is { Length: 40 } && stem.StartsWith(ContainerPrefix, StringComparison.Ordinal)
        && stem.AsSpan(ContainerPrefix.Length).IndexOfAnyExcept(LowerHex) < 0;

    /// <summary>
    /// The AppContainer profile a launch runs in: <c>&lt;stem&gt;.t1</c>, <c>.t2</c> or <c>.t3</c> for a tier's own container,
    /// <c>.vf</c> for the write tier's verifiers (audit 2026-12-02, C1).
    /// </summary>
    /// <exception cref="ContainmentException">The stem is not a container stem, the tier has no container, or the role is not the tier's to have.</exception>
    public static string ContainerProfile(string stem, ContainmentTier tier, ContainerRole role) =>
        RequireStem(stem) + "." + Container(tier, role);

    /// <summary>Every container profile of a stem, in a fixed order.</summary>
    /// <exception cref="ContainmentException">The stem is not a container stem.</exception>
    public static IReadOnlyList<string> ContainerProfiles(string stem) =>
    [
        ContainerProfile(stem, ContainmentTier.ReadOnly, ContainerRole.Tier),
        ContainerProfile(stem, ContainmentTier.Write, ContainerRole.Tier),
        ContainerProfile(stem, ContainmentTier.WriteNet, ContainerRole.Tier),
        ContainerProfile(stem, ContainmentTier.Write, ContainerRole.Verifier),
    ];

    /// <summary>
    /// The container profiles a workspace had from audit 2026-12-02 (C1) until 2026-12-03, named by its id:
    /// <c>ag1s.ws.&lt;workspaceId32&gt;.t1</c> and so on. Nothing launches in them any more; the workspace's next launch, its
    /// revoke and an uninstall delete them.
    /// </summary>
    public static IReadOnlyList<string> LegacyContainerProfiles(WorkspaceId workspaceId) =>
        [.. ((string[])["t1", "t2", "t3", "vf"]).Select(container => Profile(workspaceId) + "." + container)];

    /// <summary>
    /// Every profile name a workspace's grant may have registered: its container profiles, those named by its id before
    /// 2026-12-03, and the single profile of before audit 2026-12-02. Revoke, uninstall and the probe's cleanup delete exactly these.
    /// </summary>
    /// <exception cref="ContainmentException">The stem is not a container stem.</exception>
    public static IReadOnlyList<string> OwnedProfiles(WorkspaceId workspaceId, string stem) =>
        [Profile(workspaceId), .. LegacyContainerProfiles(workspaceId), .. ContainerProfiles(stem)];

    /// <summary>The capability that reads a workspace: <c>ag1s.ws.&lt;workspaceId32&gt;.r</c>.</summary>
    public static string WorkspaceRead(WorkspaceId workspaceId) => Profile(workspaceId) + ".r";

    /// <summary>The capability that modifies a workspace: <c>ag1s.ws.&lt;workspaceId32&gt;.w</c>.</summary>
    public static string WorkspaceWrite(WorkspaceId workspaceId) => Profile(workspaceId) + ".w";

    /// <summary>
    /// The capability for one container's scratch directory in a session: <c>ag1s.ses.&lt;sessionId32&gt;.t1.rw</c>,
    /// <c>.t2.rw</c>, <c>.t3.rw</c> or <c>.vf.rw</c> (audit 2026-12-02, C2). No container holds another's, so what one
    /// tier leaves in its profile directories never becomes another's configuration.
    /// </summary>
    /// <exception cref="ContainmentException">The tier has no container, or the role is not the tier's to have.</exception>
    public static string SessionScratch(SessionId sessionId, ContainmentTier tier, ContainerRole role) =>
        "ag1s.ses." + Hex(sessionId.Value) + "." + Container(tier, role) + ".rw";

    /// <summary>
    /// The short name of a container: <c>t1</c>, <c>t2</c> or <c>t3</c> for a tier's own, <c>vf</c> for the write tier's
    /// verifiers. It ends the container's profile name and names its scratch directory and capability.
    /// </summary>
    /// <exception cref="ContainmentException">The tier has no container, or the role is not the tier's to have.</exception>
    public static string Container(ContainmentTier tier, ContainerRole role) => (tier, role) switch
    {
        (ContainmentTier.ReadOnly, ContainerRole.Tier) => "t1",
        (ContainmentTier.Write, ContainerRole.Tier) => "t2",
        (ContainmentTier.WriteNet, ContainerRole.Tier) => "t3",
        (ContainmentTier.Write, ContainerRole.Verifier) => "vf",
        _ => throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"Tier {tier} has no AppContainer for the role {role}."),
    };

    /// <summary>
    /// The named capabilities of an AppContainer tier, in a fixed order. No tier holds a network capability, T3's
    /// included (design spec revisions 7 and 32): what T3 sends to the network, the Host sends for it. The write
    /// tier's verifiers hold what the write tier holds, with a scratch capability of their own. Every tier holds
    /// <see cref="Traverse"/>, which reaches the folders above its files and nothing in them (audit 2026-12-02, W).
    /// </summary>
    public static IReadOnlyList<string> ForTier(ContainmentTier tier, WorkspaceId workspaceId, SessionId sessionId, ContainerRole role = ContainerRole.Tier) => tier switch
    {
        ContainmentTier.ReadOnly => [WorkspaceRead(workspaceId), Toolchain, SessionScratch(sessionId, tier, role), Traverse],
        ContainmentTier.Write or ContainmentTier.WriteNet =>
            [WorkspaceRead(workspaceId), WorkspaceWrite(workspaceId), Toolchain, SessionScratch(sessionId, tier, role), Traverse],
        _ => throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"Tier {tier} has no AppContainer capabilities."),
    };

    private static string RequireStem(string stem) =>
        IsContainerStem(stem) ? stem : throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"'{stem}' is not a container stem.");

    private static string Hex(UInt128 value) => value.ToString("x32", CultureInfo.InvariantCulture);
}
