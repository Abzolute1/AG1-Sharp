using System.Globalization;
using System.Reflection;

namespace Ag1.Gate.Steps;

/// <summary>
/// G13, release only (P8.4 contract 6; plan revision 126, design notes H6): the payload put together from
/// G7's published installation and the desktop's Release output, its manifest and <c>ag1s-&lt;version&gt;-win-x64.zip</c>, in
/// <c>artifacts/release</c>. G8's SBOM comes after the phase steps; the release workflow attaches it, and the build-provenance
/// attestation. Authenticode signing (<c>AG1S_SIGNING_THUMBPRINT</c>) is not built: with the variable set the step fails rather
/// than publish an unsigned package as if signed.
/// </summary>
internal sealed class ReleasePackageStep : GateStep
{
    public const string DesktopOutput = "src/Ag1.Desktop/bin/Release/net10.0-windows10.0.26100.0/win-x64";

    /// <summary>
    /// The setup window's Release output. It shares the desktop's Windows App SDK and runtime files byte for byte (measured: 455 of
    /// its files, 174 MB), and its own resource index is <c>ag1s-setup.pri</c>, so it sits at the payload's top beside the desktop
    /// and adds only its own dozen files; a file the two gave with other bytes would stop the package as a conflict.
    /// </summary>
    public const string SetupOutput = "src/Ag1.Installer/bin/Release/net10.0-windows10.0.26100.0/win-x64";

    /// <summary>What a payload is put together from: the published installation, the desktop's Release output, setup's.</summary>
    public static IReadOnlyList<string> Sources(GateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return [ClientPublishStep.InstallDirectory(context), Path.Combine(context.RepositoryRoot, DesktopOutput), Path.Combine(context.RepositoryRoot, SetupOutput)];
    }

    public override string Id => "G13";

    public override string Title => "release package";

    public override bool ReleaseOnly => true;

    public override Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        string version = typeof(ReleasePackageStep).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";
        string install = ClientPublishStep.InstallDirectory(context);
        string desktop = Path.Combine(context.RepositoryRoot, DesktopOutput);
        if (!File.Exists(Path.Combine(install, "ag1s.exe")) || !File.Exists(Path.Combine(desktop, "ag1s-desktop.exe")) || !File.Exists(Path.Combine(context.RepositoryRoot, SetupOutput, "ag1s-setup.exe")))
        {
            return Task.FromResult(StepVerdict.Fail("the published installation, the desktop's or setup's Release build is missing; G7 and P6's G2 make them"));
        }

        string release = Path.Combine(context.RepositoryRoot, "artifacts", "release");
        string payload = Path.Combine(release, "payload");
        IReadOnlyList<string> conflicts;
        try
        {
            conflicts = ReleasePackage.Assemble(Sources(context), payload, context.Ids);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Task.FromResult(StepVerdict.Fail("the payload could not be replaced: " + exception.Message));
        }

        if (conflicts.Count > 0)
        {
            return Task.FromResult(StepVerdict.Fail("the payload's sources conflict: " + string.Join("; ", conflicts)));
        }

        IReadOnlyList<string> missing = ReleasePackage.Missing(payload);
        if (missing.Count > 0)
        {
            return Task.FromResult(StepVerdict.Fail("the payload lacks " + string.Join(", ", missing)));
        }

        ReleasePackage.WriteManifest(payload);
        string zip = Path.Combine(release, $"ag1s-{version}-win-x64.zip");
        ReleasePackage.Zip(payload, zip);
        int files = Directory.EnumerateFiles(payload, "*", SearchOption.AllDirectories).Count();
        string detail = string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(zip)}: {files} files with their manifest, {new FileInfo(zip).Length / 1024.0 / 1024.0:F1} MiB; SHA-256 {ReleasePackage.Hash(zip)}");
        return Task.FromResult(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AG1S_SIGNING_THUMBPRINT"))
            ? StepVerdict.Pass(detail + "; unsigned (AG1S_SIGNING_THUMBPRINT not set)")
            : StepVerdict.Fail(detail + "; AG1S_SIGNING_THUMBPRINT is set, and Authenticode signing is not built"));
    }
}
