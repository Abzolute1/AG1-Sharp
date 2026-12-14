using System.CommandLine;
using Ag1.Domain.Errors;
using Ag1.Probe.Run;
using Ag1.Security.Windows;

namespace Ag1.Probe;

/// <summary>
/// <c>cleanup [--check]</c>: run outside any container, applies the manifest of every test run that ended without revoking
/// what it listed (access entries, folders it created, AppContainer profiles its grants may have created) and deletes every
/// canary credential of the probe harness, for the case where a test run was killed before it could remove them
/// (design spec P2.9, revisions 13 and 14). It never sweeps by prefix: a profile no test manifest names, such as one of
/// a workspace the user granted, is never deleted (audit 2026-12-02, C8); it is listed, and kept. With <c>--check</c> it
/// deletes nothing and only reports every <c>ag1s.*</c> profile it finds: exit code 0 when the machine is clean, 3 when
/// something is left.
/// </summary>
internal static class CleanupCommand
{
    private const int Failed = 1;
    private const int SomethingLeft = 3;

    public static Command Create()
    {
        var check = new Option<bool>("--check") { Description = "Report what is left and delete nothing; exit code 3 when something is." };
        var command = new Command("cleanup", "Remove what killed test runs left: what their manifests name, and every canary credential of the current user.");
        command.Options.Add(check);
        command.SetAction(parseResult => Run(parseResult.GetValue(check)));
        return command;
    }

    private static int Run(bool check)
    {
        try
        {
            IReadOnlyList<string> profiles = ContainmentMaintenance.RegisteredProfiles();
            IReadOnlyList<string> credentials = CanaryCredentials.Find();
            IReadOnlyList<(string File, IReadOnlyList<ManifestEntry> Left)> manifests = TestManifests.OfEndedRuns();
            HashSet<string> named = new(
                manifests.SelectMany(static manifest => manifest.Left).Where(static entry => string.Equals(entry.Kind, ManifestEntry.Profile, StringComparison.Ordinal)).Select(static entry => entry.Path),
                StringComparer.OrdinalIgnoreCase);
            string verb = check ? "found" : "deleted";
            if (!check)
            {
                credentials = [.. credentials.Where(CanaryCredentials.Delete)];
                foreach ((string file, IReadOnlyList<ManifestEntry> left) in manifests)
                {
                    TestManifests.Apply(file, left);
                }
            }

            foreach (string name in profiles)
            {
                Console.Out.WriteLine(check || named.Contains(name) ? $"{verb} profile {name}" : $"kept profile {name}: no test manifest names it");
            }

            foreach (string target in credentials)
            {
                Console.Out.WriteLine($"{verb} credential {target}");
            }

            foreach ((string file, IReadOnlyList<ManifestEntry> left) in manifests)
            {
                Console.Out.WriteLine($"{verb} the manifest of an ended test run, {Path.GetFileName(file)}, with {left.Count} entries never revoked: {string.Join("; ", left.Select(static entry => $"{entry.Kind} {entry.Path}"))}");
            }

            int deletedProfiles = check ? profiles.Count : profiles.Count(named.Contains);
            Console.Out.WriteLine($"{deletedProfiles} profiles, {credentials.Count} canary credentials and {manifests.Count} manifests of ended test runs {verb}");
            return check && profiles.Count + credentials.Count + manifests.Count > 0 ? SomethingLeft : 0;
        }
        catch (Exception error) when (error is ContainmentException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error is ContainmentException containment ? $"{containment.Code}: {containment.Message}" : error.Message);
            return Failed;
        }
    }
}
