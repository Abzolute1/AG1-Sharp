namespace Ag1.Host.Web;

/// <summary>The file <c>web-search.json</c> (2026-12-03): the user's web search choices.</summary>
/// <param name="Version">The file's version, <see cref="CurrentVersion"/>.</param>
/// <param name="Provider">The search chosen; the default when absent.</param>
/// <param name="Region">The region chosen; none when absent.</param>
/// <param name="Icons">Where icons come from; from the sites themselves when absent.</param>
internal sealed record WebSettingsFile(int Version, string? Provider = null, string? Region = null, string? Icons = null)
{
    /// <summary>The version this build writes.</summary>
    public const int CurrentVersion = 1;
}
