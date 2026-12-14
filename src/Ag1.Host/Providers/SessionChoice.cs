namespace Ag1.Host.Providers;

/// <summary>One session's choice.</summary>
/// <param name="Profile">The profile's id.</param>
/// <param name="Effort">The effort chosen for the session; null for the profile's.</param>
internal sealed record SessionChoice(string Profile, string? Effort = null);
