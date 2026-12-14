namespace Ag1.Domain.Providers;

/// <summary>
/// Where a request may go: these origins only; loopback addresses only when the profile is local; private or loopback ones only
/// when it is private. The Host's egress reaches a local or private origin only when the owner's provider store names it, so a
/// scope alone never opens one (audit 2026-12-02, P1).
/// </summary>
/// <param name="Origins">The allowed origins, as <see cref="ProviderProfile.Origin"/> gives them.</param>
/// <param name="Local">Whether the profile is local.</param>
/// <param name="Private">Whether the profile is on the owner's own network.</param>
public sealed record EgressScope(IReadOnlyList<string> Origins, bool Local, bool Private = false)
{
    /// <summary>Whether the request goes to a server the owner runs, by <c>http</c> or <c>https</c> on any port.</summary>
    public bool SelfHosted => Local || Private;

    /// <summary>The scope of <paramref name="profile"/>: its own origin.</summary>
    public static EgressScope Of(ProviderProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return new EgressScope([profile.Origin], profile.Local, profile.Private);
    }
}
