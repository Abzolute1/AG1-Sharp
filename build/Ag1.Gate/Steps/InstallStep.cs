using System.Diagnostics;
using System.Globalization;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32;

namespace Ag1.Gate.Steps;

/// <summary>
/// G15, §11's EX-D1 to EX-D3 and AC-8.06 (plan revision 130, design notes H9), in an isolated profile: the
/// release payload made from G7's installation and the desktop's Release build; <c>ag1s setup install</c> run from it, not
/// elevated, within 60 s; the installed client then used (a workspace granted, a secret stored, a goal run); <c>uninstall
/// --purge</c>; and the snapshot of <see cref="InstallSnapshot"/> taken before the install and after the uninstall compared, with no
/// difference allowed. Then a second install, used, and <c>uninstall</c> without <c>--purge</c>: only the data root and this
/// install's credentials may remain, and the uninstall must list them. The profile's folders, its registry key and this run's
/// own credentials are removed at the end. The user's own <c>PATH</c>, uninstall entry and notification registrations are never
/// touched; the snapshot shows that they did not change.
/// </summary>
internal sealed class InstallStep : GateStep
{
    private const string Secret = "sk-install-test-5d81c2";
    private static readonly TimeSpan InstallLimit = TimeSpan.FromSeconds(60);

    public override string Id => "G15";

    public override string Title => "install and uninstall in an isolated profile";

    public override async Task<StepVerdict> RunAsync(GateContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!OperatingSystem.IsWindows())
        {
            return StepVerdict.Fail("G15 runs on Windows only");
        }

        string install = ClientPublishStep.InstallDirectory(context);
        string desktop = Path.Combine(context.RepositoryRoot, ReleasePackageStep.DesktopOutput);
        string runner = Path.Combine(context.RepositoryRoot, "tests", "Ag1.ConsoleRunner", "bin", "Release", "net10.0-windows10.0.26100.0", "ag1s-consolerunner.exe");
        if (!File.Exists(Path.Combine(install, "ag1s.exe")) || !File.Exists(Path.Combine(desktop, "ag1s-desktop.exe")) || !File.Exists(Path.Combine(context.RepositoryRoot, ReleasePackageStep.SetupOutput, "ag1s-setup.exe")) || !File.Exists(runner) || !File.Exists(ProbePublishStep.ProbePath(context)))
        {
            return StepVerdict.Fail("the published installation, the desktop's or setup's Release build, the console runner or the probe is missing; G2, G7 and the probe's publish make them");
        }

        if (new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
        {
            return StepVerdict.Fail("the gate runs elevated, so EX-D1's 'non-elevated' cannot be shown; run it from a terminal that is not elevated");
        }

        var run = new IsolatedInstall(context, runner, Path.Combine(context.GateDirectory, "install-test"));
        try
        {
            run.Prepare(install, desktop);
            string? problem = await run.PurgedAsync(cancellationToken).ConfigureAwait(false) ?? await run.KeptAsync(cancellationToken).ConfigureAwait(false);
            if (problem is not null)
            {
                Console.WriteLine("Install check failed before cleanup: " + FirstTurnEvidence.Labels(problem));
            }

            return problem is null ? StepVerdict.Pass(string.Join("; ", run.Findings)) : StepVerdict.Fail(problem);
        }
        finally
        {
            // A cancelled test can still own a grant. Allow the installed client time to revoke it.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            await run.CleanUpAsync(cleanup.Token).ConfigureAwait(false);
        }
    }

    /// <summary>One isolated profile, its payload, workspace and answers, and what was found.</summary>
    [SupportedOSPlatform("windows")]
    private sealed class IsolatedInstall(GateContext context, string runner, string directory)
    {
        private bool _ownsTestTargets;

        public List<string> Findings { get; } = [];

        private string Payload => Path.Combine(directory, "payload");

        // The host enforces a short data path so AppContainer tools can run.
        // Use a fresh, atomically allocated profile independent of the checkout's depth.
        private string Profile { get; } = Directory.CreateTempSubdirectory("ag1s-install-").FullName;

        private string Workspace => Path.Combine(directory, "workspace");

        private string RegistryKey => @"Software\AG1Sharp-SetupProfiles\" + ProfileName();

        private string Installed => Path.Combine(Profile, "Local", "Programs", "AG1Sharp");

        private string DataRoot => Path.Combine(Profile, "Local", "AG1Sharp");

        private Dictionary<string, string> Environment => new(StringComparer.Ordinal)
        {
            ["AG1S_SETUP_PROFILE"] = Profile,
            ["AG1S_DATA_DIR"] = DataRoot,
        };

        public void Prepare(string install, string desktop)
        {
            // The workspace folder stays, emptied, so that the Host's containers for it are the same each run (2026-12-03).
            StableWorkspace.Clear(directory, Workspace);

            IReadOnlyList<string> conflicts = ReleasePackage.Assemble([install, desktop, Path.Combine(context.RepositoryRoot, ReleasePackageStep.SetupOutput)], Payload, context.Ids);
            if (conflicts.Count > 0)
            {
                throw new InvalidOperationException("the payload's sources conflict: " + string.Join("; ", conflicts));
            }

            ReleasePackage.WriteManifest(Payload);

            // What a user's profile already has: the two programs folders, a PATH of their own and the uninstall key's parent.
            Directory.CreateDirectory(Path.Combine(Profile, "Local", "Programs"));
            Directory.CreateDirectory(Path.Combine(Profile, "Roaming", "Microsoft", "Windows", "Start Menu", "Programs"));
            using (RegistryKey environment = Registry.CurrentUser.CreateSubKey(RegistryKey + @"\Environment"))
            {
                environment.SetValue("Path", @"%USERPROFILE%\bin", RegistryValueKind.ExpandString);
            }

            Registry.CurrentUser.CreateSubKey(RegistryKey + @"\Software\Microsoft\Windows\CurrentVersion\Uninstall").Dispose();
            string sample = Path.Combine(context.RepositoryRoot, "fixtures", "workspaces", "p3-sample");
            foreach (string file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
            {
                string target = Path.Combine(Workspace, Path.GetRelativePath(sample, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            File.WriteAllText(Path.Combine(directory, "approve.txt"), string.Concat(Enumerable.Repeat("approve\n", 20)));
            File.WriteAllText(Path.Combine(directory, "secret-typed.txt"), Secret + "\n");
            File.WriteAllText(Path.Combine(directory, "goal.jsonl"), GoalTranscript());

            // After its goal's turn, run is a conversation at the console; an empty line ends it.
            File.WriteAllText(Path.Combine(directory, "end-typed.txt"), "\n");
        }

        /// <summary>EX-D1 and EX-D2: install, use, <c>uninstall --purge</c>, and no difference.</summary>
        public async Task<string?> PurgedAsync(CancellationToken cancellationToken)
        {
            SortedDictionary<string, string> before = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
            var scope = new InstallCredentialScope(DataRoot);
            if (before.Keys.Any(key => key.StartsWith("credential ", StringComparison.Ordinal) && scope.Contains(key["credential ".Length..])))
            {
                return "the isolated install's credential scope is already in use";
            }

            _ownsTestTargets = true;
            string? problem = await InstallAsync(cancellationToken).ConfigureAwait(false)
                ?? await UseAsync(goal: true, cancellationToken).ConfigureAwait(false)
                ?? await UninstallAsync(purge: true, cancellationToken).ConfigureAwait(false);
            if (problem is not null)
            {
                return problem;
            }

            IReadOnlyList<string> differences = InstallSnapshot.Differences(before, await SnapshotAsync(cancellationToken).ConfigureAwait(false));
            Findings.Add(string.Create(CultureInfo.InvariantCulture, $"EX-D2: after install, use and uninstall --purge, {before.Count} snapshot entries compared, {differences.Count} differ"));
            return differences.Count == 0 ? null : "EX-D2: the snapshot after uninstall --purge differs: " + string.Join("; ", differences.Take(20));
        }

        /// <summary>EX-D3: install, use, <c>uninstall</c>: only the data root and this install's keys remain, and are listed.</summary>
        public async Task<string?> KeptAsync(CancellationToken cancellationToken)
        {
            SortedDictionary<string, string> before = await SnapshotAsync(cancellationToken).ConfigureAwait(false);
            string? problem = await InstallAsync(cancellationToken).ConfigureAwait(false) ?? await UseAsync(goal: false, cancellationToken).ConfigureAwait(false);
            if (problem is not null)
            {
                return problem;
            }

            CommandResult uninstalled = await ConsoleAsync("uninstall-kept", Path.Combine(Installed, "ag1s.exe"), null, cancellationToken, "setup", "uninstall", "--approve-script", Path.Combine(directory, "approve.txt")).ConfigureAwait(false);
            if (uninstalled.ExitCode != 0 || !await GoneAsync(Installed, cancellationToken).ConfigureAwait(false))
            {
                return $"EX-D3: ag1s setup uninstall exited {uninstalled.ExitCode} or left the program behind";
            }

            IReadOnlyList<string> differences = InstallSnapshot.Differences(before, await SnapshotAsync(cancellationToken).ConfigureAwait(false));
            var scope = new InstallCredentialScope(DataRoot);
            string dataRoot = Path.GetRelativePath(Profile, DataRoot);
            bool IsKeptData(string line) =>
                string.Equals(line, "added: folder " + dataRoot, StringComparison.Ordinal)
                || line.StartsWith("added: folder " + dataRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || line.StartsWith("added: file " + dataRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal);
            string[] others = [.. differences.Where(line => !IsKeptData(line) && !(line.StartsWith("added: credential ", StringComparison.Ordinal) && scope.IsTestTarget(line["added: credential ".Length..])))];
            string[] kept = [.. differences.Where(static line => line.StartsWith("added: credential ", StringComparison.Ordinal)).Select(static line => line["added: credential ".Length..])];
            string[] unlisted = [.. kept.Where(name => !uninstalled.Output.Contains(name, StringComparison.Ordinal))];
            bool dataListed = uninstalled.Output.Contains(DataRoot, StringComparison.OrdinalIgnoreCase);
            Findings.Add(string.Create(CultureInfo.InvariantCulture, $"EX-D3: uninstall kept the data root and {kept.Length} key(s), and listed {(dataListed ? "the data root" : "not the data root")} and {kept.Length - unlisted.Length} of them"));
            return others.Length == 0 && kept.Length == 2 && unlisted.Length == 0 && dataListed
                ? null
                : $"EX-D3: other differences: {string.Join("; ", others.Take(20))}; keys kept {kept.Length}, unlisted {string.Join("; ", unlisted)}; data root listed {dataListed}";
        }

        public async Task CleanUpAsync(CancellationToken cancellationToken)
        {
            // An assertion, a failed goal or cancellation can skip the normal uninstall.
            // Never discard its journal while the isolated Host still owns the workspace.
            if (_ownsTestTargets && File.Exists(Path.Combine(Installed, "ag1s.exe")) &&
                await UninstallAsync(purge: true, cancellationToken).ConfigureAwait(false) is { } error)
            {
                throw new InvalidOperationException($"Could not revoke the isolated test install in {Profile}. {error}");
            }

            foreach (Process process in Process.GetProcessesByName("ag1s-host"))
            {
                using (process)
                {
                    if (process.MainModule?.FileName?.StartsWith(Installed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        process.Kill(entireProcessTree: true);
                        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
            }

            // A second instance of the product may have saved a key since the first snapshot.
            if (_ownsTestTargets)
            {
                var scope = new InstallCredentialScope(DataRoot);
                foreach (string target in (await CredentialNamesAsync(cancellationToken).ConfigureAwait(false)).Where(scope.IsTestTarget))
                {
                    CommandResult removed = await context.RunAsync(new CommandSpec("cmdkey", ["/delete:" + target], "install-test-cmdkey-delete"), cancellationToken).ConfigureAwait(false);
                    if (removed.ExitCode != 0)
                    {
                        throw new InvalidOperationException("Could not remove a test credential from the isolated install.");
                    }
                }
            }

            Registry.CurrentUser.DeleteSubKeyTree(RegistryKey, throwOnMissingSubKey: false);
            using (RegistryKey? profiles = Registry.CurrentUser.OpenSubKey(@"Software\AG1Sharp-SetupProfiles"))
            {
                if (profiles is { SubKeyCount: 0, ValueCount: 0 })
                {
                    Registry.CurrentUser.DeleteSubKey(@"Software\AG1Sharp-SetupProfiles", throwOnMissingSubKey: false);
                }
            }

            if (Directory.Exists(Profile))
            {
                Directory.Delete(Profile, recursive: true);
            }
        }

        private async Task<string?> InstallAsync(CancellationToken cancellationToken)
        {
            string client = Path.Combine(Payload, "ag1s.exe");
            string manifest = await File.ReadAllTextAsync(client, System.Text.Encoding.Latin1, cancellationToken).ConfigureAwait(false);
            if (manifest.Contains("requireAdministrator", StringComparison.Ordinal) || manifest.Contains("highestAvailable", StringComparison.Ordinal))
            {
                return "EX-D1: ag1s.exe's manifest asks for elevation";
            }

            CommandResult installed = await context.RunAsync(new CommandSpec(client, ["setup", "install"], "install-test-install", Environment), cancellationToken).ConfigureAwait(false);
            using RegistryKey? path = Registry.CurrentUser.OpenSubKey(RegistryKey + @"\Environment");
            bool onPath = (path?.GetValue("Path", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string)?.Contains(Installed, StringComparison.OrdinalIgnoreCase) == true;
            Findings.Add(string.Create(CultureInfo.InvariantCulture, $"EX-D1: ag1s setup install, not elevated, exited {installed.ExitCode} in {installed.Duration.TotalSeconds:F1} s"));
            return installed.ExitCode == 0 && installed.Duration <= InstallLimit && onPath && File.Exists(Path.Combine(Installed, "ag1s-host.exe"))
                ? null
                : $"EX-D1: ag1s setup install exited {installed.ExitCode} in {installed.Duration.TotalSeconds:F1} s (limit 60 s), on the PATH {onPath}";
        }

        /// <summary>A workspace granted, a secret stored and, the first time, a goal run, all through the installed client.</summary>
        private async Task<string?> UseAsync(bool goal, CancellationToken cancellationToken)
        {
            string client = Path.Combine(Installed, "ag1s.exe");
            string approve = Path.Combine(directory, "approve.txt");
            CommandResult granted = await ConsoleAsync("grant", client, null, cancellationToken, "workspace", "grant", Workspace, "--approve-script", approve).ConfigureAwait(false);
            CommandResult stored = await ConsoleAsync("secret", client, Path.Combine(directory, "secret-typed.txt"), cancellationToken, "secret", "set", "provider", "install-test", "--approve-script", approve).ConfigureAwait(false);
            if (granted.ExitCode != 0 || stored.ExitCode != 0 || stored.Output.Contains(Secret, StringComparison.Ordinal))
            {
                Console.WriteLine($"Grant [{FirstTurnEvidence.Labels(granted.Output)}], store exit {stored.ExitCode}.");
                return $"use: ag1s workspace grant exited {granted.ExitCode}, ag1s secret set exited {stored.ExitCode}{(stored.Output.Contains(Secret, StringComparison.Ordinal) ? " and showed the value" : string.Empty)}";
            }

            if (!goal)
            {
                return null;
            }

            CommandResult ran = await ConsoleAsync("goal", client, Path.Combine(directory, "end-typed.txt"), cancellationToken, "run", "--workspace", Workspace, "--goal", "Write NOTES.md about this repository.", "--transcript", Path.Combine(directory, "goal.jsonl"), "--approve-script", approve).ConfigureAwait(false);
            string notes = Path.Combine(Workspace, "NOTES.md");
            bool wrote = File.Exists(notes) && string.Equals(await File.ReadAllTextAsync(notes, cancellationToken).ConfigureAwait(false), "# Notes\n", StringComparison.Ordinal);
            Findings.Add(string.Create(CultureInfo.InvariantCulture, $"use: a workspace granted, a secret stored, a goal run (exit {ran.ExitCode}, NOTES.md {(wrote ? "written" : "not written")})"));
            File.Delete(notes);
            bool review = ran.Output.Contains("Review required", StringComparison.Ordinal);
            Console.WriteLine($"Goal {ran.ExitCode} wrote {wrote}, review {review} [{FirstTurnEvidence.Labels(ran.Output)}].");
            return wrote && ran.ExitCode == 0 && review ? null : $"use: the goal run exited {ran.ExitCode}, NOTES.md written {wrote}, requested review {review}";
        }

        private async Task<string?> UninstallAsync(bool purge, CancellationToken cancellationToken)
        {
            CommandResult uninstalled = await ConsoleAsync("uninstall-purge", Path.Combine(Installed, "ag1s.exe"), null, cancellationToken, "setup", "uninstall", purge ? "--purge" : string.Empty, "--approve-script", Path.Combine(directory, "approve.txt")).ConfigureAwait(false);
            if (uninstalled.ExitCode != 0)
            {
                FirstTurnEvidence.ShowFailure(DataRoot);
            }

            return uninstalled.ExitCode == 0 && await GoneAsync(Installed, cancellationToken).ConfigureAwait(false)
                ? null
                : $"EX-D2: ag1s setup uninstall --purge exited {uninstalled.ExitCode} or left the program behind [{FirstTurnEvidence.Labels(uninstalled.Output)}]";
        }

        private async Task<IReadOnlyList<string>> CredentialNamesAsync(CancellationToken cancellationToken)
        {
            CommandResult result = await context.RunAsync(new CommandSpec("cmdkey", ["/list"], "install-test-cmdkey") { OmitOutputFromLog = true }, cancellationToken).ConfigureAwait(false);
            return result.ExitCode == 0
                ? InstallSnapshot.Credentials(result.Output)
                : throw new InvalidOperationException("Could not check the isolated install's credentials.");
        }

        private async Task<SortedDictionary<string, string>> SnapshotAsync(CancellationToken cancellationToken)
        {
            IReadOnlyList<string> credentials = await CredentialNamesAsync(cancellationToken).ConfigureAwait(false);
            CommandResult profiles = await context.RunAsync(new CommandSpec(ProbePublishStep.ProbePath(context), ["cleanup", "--check"], "install-test-profiles") { OmitOutputFromLog = true }, cancellationToken).ConfigureAwait(false);
            if (profiles.ExitCode is not (0 or 3))
            {
                throw new InvalidOperationException("Could not check installed AppContainer profiles.");
            }

            return InstallSnapshot.Take(Profile, RegistryKey, Workspace, credentials, InstallSnapshot.Profiles(profiles.Output));
        }

        /// <summary>The installed client under a pseudoconsole: the owner role needs a console, offline or not (S-P3-36).</summary>
        private Task<CommandResult> ConsoleAsync(string name, string client, string? typed, CancellationToken cancellationToken, params string[] arguments) =>
            context.RunAsync(new CommandSpec(runner, [.. typed is null ? [] : new[] { "--input", typed }, client, .. arguments.Where(static argument => argument.Length > 0)], "install-test-" + name, Environment), cancellationToken);

        /// <summary>Whether <paramref name="folder"/> is gone within 30 s: the client deletes itself once it has ended.</summary>
        private static async Task<bool> GoneAsync(string folder, CancellationToken cancellationToken)
        {
            for (int attempt = 0; attempt < 150 && Directory.Exists(folder); attempt++)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200), TimeProvider.System, cancellationToken).ConfigureAwait(false);
            }

            return !Directory.Exists(folder);
        }

        private string ProfileName() =>
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Profile)).ToUpperInvariant())))[..16];

        /// <summary>The model writes NOTES.md and calls complete to submit the unverified work for review.</summary>
        private static string GoalTranscript() =>
            "{\"format\":\"ag1s-transcript\",\"version\":1,\"seed\":1}\n"
            + "{\"expectRequestDigest\":null,\"respond\":[{\"event\":\"tool-call-start\",\"id\":\"c1\",\"name\":\"write\"},{\"event\":\"tool-call-args-delta\",\"id\":\"c1\",\"delta\":\"{\\\"path\\\":\\\"NOTES.md\\\",\\\"content\\\":\\\"# Notes\\\\n\\\",\\\"expectedSha256\\\":\\\"absent\\\"}\"},{\"event\":\"tool-call-end\",\"id\":\"c1\"},{\"event\":\"usage\",\"input\":100,\"output\":20},{\"event\":\"stop\",\"reason\":\"ToolUse\"}]}\n"
            + "{\"expectRequestDigest\":null,\"respond\":[{\"event\":\"tool-call-start\",\"id\":\"c2\",\"name\":\"complete\"},{\"event\":\"tool-call-args-delta\",\"id\":\"c2\",\"delta\":\"{\\\"summary\\\":\\\"NOTES.md is written.\\\",\\\"evidence\\\":[]}\"},{\"event\":\"tool-call-end\",\"id\":\"c2\"},{\"event\":\"usage\",\"input\":100,\"output\":20},{\"event\":\"stop\",\"reason\":\"ToolUse\"}]}\n"
            + "{\"expectRequestDigest\":null,\"respond\":[{\"event\":\"text-delta\",\"text\":\"NOTES.md is written.\"},{\"event\":\"usage\",\"input\":100,\"output\":10},{\"event\":\"stop\",\"reason\":\"EndTurn\"}]}\n";
    }
}
