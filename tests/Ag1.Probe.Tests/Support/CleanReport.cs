namespace Ag1.Probe.Tests.Support;

/// <summary>What was left on the machine after the grants of a matrix run were revoked and its canaries removed.</summary>
/// <param name="DescriptorDifferences">Diagnostics when a root does not have its original descriptor back, byte for byte.</param>
/// <param name="ProfilesLeft">The AppContainer profiles of the run that are still registered.</param>
/// <param name="PackageDirectoriesLeft">The profile directories of the run still present under <c>%LOCALAPPDATA%\Packages</c>.</param>
/// <param name="SessionDirectoriesLeft">The session scratch directories of the run still present.</param>
/// <param name="CanaryCredentialLeft">Whether the canary credential can still be read.</param>
internal sealed record CleanReport(
    string? DescriptorDifferences,
    IReadOnlyList<string> ProfilesLeft,
    IReadOnlyList<string> PackageDirectoriesLeft,
    IReadOnlyList<string> SessionDirectoriesLeft,
    bool CanaryCredentialLeft);
