namespace Ag1.Tools.Data;

/// <summary>
/// What the tool host's internal <c>detect</c> found at the workspace root (P4.4 contract 8; plan revision 40, C1): the
/// verifier markers present, the names of <c>package.json</c>'s scripts, and the configured CMake build directories.
/// </summary>
/// <param name="Markers">The root files whose names a profile's marker names, in order.</param>
/// <param name="Scripts">The script names of the root <c>package.json</c>; empty when it has none or cannot be read as JSON.</param>
/// <param name="CmakeDirectories">The direct children of the root that hold <c>CMakeCache.txt</c>, in order.</param>
/// <param name="VerifyFile"><c>.ag1s/verify.json</c> as it was read (plan revision 42, R9); null when there is none.</param>
/// <param name="IgnoreRules">
/// The fingerprint of the ignore rules in force, as lower-case hex (audit of 2026-12-02, G1): the defaults' version,
/// <c>.ag1s/ignore</c>'s digest and the places the defaults apply. A goal pins it in its verifier configuration.
/// </param>
public sealed record DetectData(IReadOnlyList<string> Markers, IReadOnlyList<string> Scripts, IReadOnlyList<string> CmakeDirectories, VerifyFileData? VerifyFile, string? IgnoreRules = null);
