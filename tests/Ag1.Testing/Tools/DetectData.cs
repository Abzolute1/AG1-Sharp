namespace Ag1.Testing.Tools;

/// <summary>What the internal <c>detect</c> reports (plan revision 40, C1).</summary>
/// <param name="Markers">The markers at the workspace root.</param>
/// <param name="Scripts">The script names of the root <c>package.json</c>.</param>
/// <param name="CmakeDirectories">The direct children of the root that hold <c>CMakeCache.txt</c>.</param>
/// <param name="VerifyFile"><c>.ag1s/verify.json</c> as it was read (plan revision 42, R9); null when there is none.</param>
/// <param name="IgnoreRules">The ignore rules' fingerprint (audit of 2026-12-02, G1); null when the script reports none.</param>
public sealed record DetectData(IReadOnlyList<string> Markers, IReadOnlyList<string> Scripts, IReadOnlyList<string> CmakeDirectories, VerifyFileData? VerifyFile, string? IgnoreRules = null);
