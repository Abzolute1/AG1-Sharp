using System.Globalization;
using Ag1.Probe.Run;
using Ag1.Security.Windows;
using Ag1.Security.Windows.Grants;
using Ag1.Security.Windows.Profiles;
using Ag1.Testing.Containment;
using Ag1.Testing.Manifest;

namespace Ag1.Probe.Tests.Run;

/// <summary>
/// The test manifests of P2.9 (plan revisions 13 and 14, row S-P2-42): what a killed test run registered and never
/// revoked is found by <c>cleanup</c> and removed, access entries by their SIDs and folders by deleting them, and a
/// run that is still alive is left alone.
/// </summary>
public sealed class ManifestTests : IDisposable
{
    private readonly string _granted = TestManifest.CreateFolder("ag1s-manifest-access-");
    private readonly string _created = TestManifest.CreateFolder("ag1s-manifest-folder-");
    private readonly string _sid = CapabilitySids.Derive("ag1s.test.manifest");
    private readonly string _dead = Path.Combine(TestManifests.Directory, string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId}-0000000000000000.jsonl"));

    public void Dispose()
    {
        if (DirectoryAcl.HasEntry(_granted, _sid))
        {
            DirectoryAcl.Remove(_granted, _sid);
        }

        TestManifest.DeleteFolder(_granted);
        if (Directory.Exists(_created))
        {
            TestManifest.DeleteFolder(_created);
        }
        else
        {
            // cleanup deleted it, as it should; the folder is gone, so this process's own manifest is satisfied.
        }

        File.Delete(_dead);
    }

    [Fact]
    public void What_a_killed_run_left_is_found_and_removed_and_a_live_run_is_left_alone()
    {
        DirectoryAcl.Grant(_granted, (_sid, DirectoryAcl.ReadAndExecute));

        // A read-only file, as git keeps its objects, does not stop the folder's removal.
        string kept = Path.Combine(_created, "objects", "08", "fe27");
        Directory.CreateDirectory(Path.GetDirectoryName(kept)!);
        File.WriteAllText(kept, "object");
        File.SetAttributes(kept, FileAttributes.ReadOnly);
        string revokedFolder = Path.Combine(_created, "revoked");
        // This process is alive, but not with this start time: the file is what a killed run of the same id left.
        File.WriteAllLines(
            _dead,
            [
                $$"""{"op":"grant","kind":"access","path":{{Json(_granted)}},"sids":["{{_sid}}"],"sddl":"D:"}""",
                $$"""{"op":"grant","kind":"folder","path":{{Json(_created)}}}""",
                $$"""{"op":"grant","kind":"folder","path":{{Json(revokedFolder)}}}""",
                $$"""{"op":"revoke","kind":"folder","path":{{Json(revokedFolder)}}}""",
                """{"op":"grant","kind":"fol""",
            ]);

        (string File, IReadOnlyList<ManifestEntry> Left) ended = Assert.Single(TestManifests.OfEndedRuns(), entry => string.Equals(entry.File, _dead, StringComparison.OrdinalIgnoreCase));
        Assert.Equal([ManifestEntry.Access, ManifestEntry.Folder], ended.Left.Select(static entry => entry.Kind), StringComparer.Ordinal);
        Assert.DoesNotContain(TestManifests.OfEndedRuns(), static entry => entry.File.Contains(string.Create(CultureInfo.InvariantCulture, $"{Environment.ProcessId}-"), StringComparison.Ordinal) && !entry.File.EndsWith("-0000000000000000.jsonl", StringComparison.Ordinal));

        TestManifests.Apply(ended.File, ended.Left);

        Assert.False(DirectoryAcl.HasEntry(_granted, _sid));
        Assert.False(Directory.Exists(_created));
        Assert.False(File.Exists(_dead));
    }

    [Fact]
    public async Task Only_a_profile_a_killed_run_named_is_deleted_and_every_other_profile_is_kept()
    {
        // Audit 2026-12-02, C8: cleanup never sweeps by prefix. A profile beside it, as a workspace the user granted has,
        // carries the same prefix and no killed run's manifest names it: it stays. Both names are of the tests' second, tiny pool
        // (2026-12-03), and registered only: no process runs in them.
        using ContainerLease lease = await ContainerPool.Fresh.LeaseAsync(TestContext.Current.CancellationToken);
        ContainmentMaintenance.DeleteContainers(lease.Stem);
        string named = lease.Stem + ".t1";
        string kept = lease.Stem + ".t2";
        TestManifest.CreatingProfiles([named, kept]);
        try
        {
            AppContainerProfile.Ensure(named);
            AppContainerProfile.Ensure(kept);
            File.WriteAllLines(
                _dead,
                [
                    $$"""{"op":"grant","kind":"profile","path":{{Json(named)}}}""",
                    $$"""{"op":"grant","kind":"profile","path":"ag1s.test.never-registered"}""",
                ]);

            (string File, IReadOnlyList<ManifestEntry> Left) ended = Assert.Single(TestManifests.OfEndedRuns(), entry => string.Equals(entry.File, _dead, StringComparison.OrdinalIgnoreCase));
            Assert.Equal([(ManifestEntry.Profile, named)], ended.Left.Select(static entry => (entry.Kind, entry.Path)));

            TestManifests.Apply(ended.File, ended.Left);

            Assert.False(AppContainerProfile.Exists(named));
            Assert.True(AppContainerProfile.Exists(kept));
            Assert.Contains(kept, ContainmentMaintenance.RegisteredProfiles(), StringComparer.OrdinalIgnoreCase);
            Assert.False(File.Exists(_dead));
        }
        finally
        {
            AppContainerProfile.Delete(named);
            AppContainerProfile.Delete(kept);
            TestManifest.DeletedProfiles([named, kept]);
        }
    }

    [Fact]
    public void A_run_that_has_exited_is_ended_even_while_something_still_holds_its_process()
    {
        // A killed test run is ended as soon as it has exited: a handle to its process, held here as a parent or a
        // harness holds one, keeps its id and start time alive but must not keep its manifest counted as a live run's.
        using var exited = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c exit 0") { UseShellExecute = false, CreateNoWindow = true })!;
        exited.WaitForExit();
        string start = ((ulong)exited.StartTime.ToFileTime()).ToString("x16", CultureInfo.InvariantCulture);
        string manifest = Path.Combine(TestManifests.Directory, string.Create(CultureInfo.InvariantCulture, $"{exited.Id}-{start}.jsonl"));
        File.WriteAllLines(manifest, [$$"""{"op":"grant","kind":"folder","path":{{Json(_created)}}}"""]);
        try
        {
            Assert.Contains(TestManifests.OfEndedRuns(), entry => string.Equals(entry.File, manifest, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            File.Delete(manifest);
        }
    }

    private static string Json(string text) => "\"" + System.Text.Json.JsonEncodedText.Encode(text) + "\"";
}
