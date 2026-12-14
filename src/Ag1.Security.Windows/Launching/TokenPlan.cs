using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Profiles;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The token a tier must have, decided before the process is created and compared with the token the process
/// actually has (design spec §6.3, §7.8 step 6).
/// </summary>
internal sealed class TokenPlan
{
    private TokenPlan(string? profileName, string? containerSid, IReadOnlyList<string> capabilitySids)
    {
        ProfileName = profileName;
        ContainerSid = containerSid;
        CapabilitySids = capabilitySids;
    }

    /// <summary>The AppContainer profile the process runs in; null in the host-control tier, which has none.</summary>
    public string? ProfileName { get; }

    /// <summary>The AppContainer SID; null in the host-control tier.</summary>
    public string? ContainerSid { get; }

    /// <summary>The exact capability set, in ordinal order; none in the host-control tier.</summary>
    public IReadOnlyList<string> CapabilitySids { get; }

    /// <summary>
    /// The plan for <paramref name="request"/>: the container of its tier and role (audit 2026-12-02, C1) among the grant's
    /// containers, named by <paramref name="stem"/>, whose profile is created when it does not exist (C8), and that container's
    /// capabilities. The host-control tier T4 has no container: its process runs with the user's own token, every privilege
    /// removed (2026-12-03, a command run with full rights).
    /// </summary>
    /// <exception cref="ContainmentException">The tier is none of the four.</exception>
    public static TokenPlan For(LaunchRequest request, WorkspaceGrant grant, string stem)
    {
        if (request.Tier == ContainmentTier.HostControl)
        {
            return new TokenPlan(null, null, []);
        }

        if (request.Tier is not (ContainmentTier.ReadOnly or ContainmentTier.Write or ContainmentTier.WriteNet))
        {
            throw new ContainmentException(ErrorCodes.LaunchRequestInvalid, $"Tier {request.Tier} is not launched.");
        }

        (string name, string sid) = ContainerProfiles.EnsureFor(grant, stem, request.Tier, request.Role);
        return new TokenPlan(name, sid, Profiles.CapabilitySids.ForTier(request.Tier, request.WorkspaceId, request.SessionId, request.Role));
    }

    /// <summary>
    /// Requires the facts read from the suspended process to be exactly this plan, in the job, not elevated: in a container, its
    /// container and capabilities; with the user's token, no container at all.
    /// </summary>
    public void Require(TokenFacts facts)
    {
        string? problem =
            !facts.InJob ? "the process is not in its job"
            : facts.IsElevated ? "the token is elevated"
            : ContainerSid is null ? (facts.IsAppContainer ? "the token is an AppContainer token, and the user's own was planned" : null)
            : !facts.IsAppContainer ? "the token is not an AppContainer token"
            : !string.Equals(facts.ContainerSid, ContainerSid, StringComparison.OrdinalIgnoreCase) ? $"the container SID is {facts.ContainerSid}, not {ContainerSid}"
            : !facts.CapabilitySids.SequenceEqual(CapabilitySids, StringComparer.OrdinalIgnoreCase) ? $"the capabilities are [{string.Join(", ", facts.CapabilitySids)}], not [{string.Join(", ", CapabilitySids)}]"
            : null;
        if (problem is not null)
        {
            throw new ContainmentException(ErrorCodes.ContainmentVerificationFailed, $"The suspended process failed verification: {problem}.");
        }
    }
}
