namespace Ag1.Gate.Steps;

/// <summary>G0: the pinned SDK line is in use and the native toolchain locator exists (design spec §3.1, FE-4).</summary>
internal sealed class EnvironmentStep : GateStep
{
    private const string SdkLine = "10.0.4";

    public override string Id => "G0";

    public override string Title => "env";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        CommandResult version = await context.RunAsync(CommandSpec.Dotnet("dotnet-version", "--version"), cancellationToken).ConfigureAwait(false);
        string sdk = version.Output.Trim();
        string vswhere = Path.Combine(
            Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? @"C:\Program Files (x86)",
            "Microsoft Visual Studio",
            "Installer",
            "vswhere.exe");
        context.Measurements["sdk"] = sdk;
        context.Measurements["os"] = Environment.OSVersion.VersionString;

        if (version.ExitCode != 0 || !sdk.StartsWith(SdkLine, StringComparison.Ordinal))
        {
            return StepVerdict.Fail($"dotnet --version printed '{sdk}'; the gate needs an SDK {SdkLine}xx");
        }

        return File.Exists(vswhere)
            ? StepVerdict.Pass($"SDK {sdk}; vswhere.exe present")
            : StepVerdict.Fail($"vswhere.exe is missing at {vswhere}; Native AOT cannot link without it");
    }
}
