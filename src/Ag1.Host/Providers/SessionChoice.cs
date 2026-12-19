namespace Ag1.Host.Providers;

/// <summary>One session's choice.</summary>
/// <param name="Profile">The profile's id.</param>
/// <param name="Effort">The effort chosen for the session; null for the profile's.</param>
/// <param name="Destination">The selected protocol, endpoint and model. Absent in older choices.</param>
internal sealed record SessionChoice(string Profile, string? Effort = null, string? Destination = null)
{
    public static string DestinationOf(Domain.Providers.ProviderProfile profile) =>
        string.Join('\n', profile.Protocol.ToString(), profile.BaseUrl.AbsoluteUri, profile.ChatPath ?? string.Empty, profile.Model);
}
