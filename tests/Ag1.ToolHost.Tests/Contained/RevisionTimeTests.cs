using System.Globalization;
using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing;
using Ag1.ToolHost.Tests.Support;

namespace Ag1.ToolHost.Tests.Contained;

/// <summary>
/// Design spec P4.9, the risk "full content hashing is slow on large workspaces": how long the source revision takes
/// on a workspace at the limits of P4.4 contract 9, measured through the native tool host in the read-only tier, the
/// path the Host asks it by, and written to <c>artifacts/perf</c> for the exit report. The Host waits 120 seconds for a word
/// from the tool host (<c>ToolHostConnection.RevisionSilence</c>), its answer or a <c>workspace.progress</c>, and 30 minutes in
/// all; so a workspace inside the limits must never go that long without one, or it would fail as a tool host that does not
/// answer instead of being certified. Before 2026-12-11 the 120 seconds were the whole wait, and a busy machine took 124 to
/// 194 s: the whole time is still written down, but what is held to the wait is the longest silence, which the tool host's own
/// progress keeps near two seconds however slow the machine is.
/// </summary>
[Collection(SerialTiming.Name)]
[Trait(SerialTiming.Trait, SerialTiming.Budget)]
public sealed class RevisionTimeTests
{
    /// <summary>200 directories of 1,000 files: contract 9's 200,000 files, none of them in a crowded directory.</summary>
    private const int Directories = 200, FilesPerDirectory = 1_000;

    /// <summary>The largest size at which 200,000 files stay within contract 9's 2 GiB.</summary>
    private const int FileBytes = (int)(2L * 1024 * 1024 * 1024 / (Directories * FilesPerDirectory));

    private const int Runs = 3;
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(120), Ceiling = TimeSpan.FromMinutes(30);

    /// <summary>The most a silence may take here, a quarter of the Host's wait: the walk before the first file is read is silent, and took up to 15 s on a busy machine.</summary>
    private static readonly TimeSpan SilenceBound = Silence / 4;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_revisions_of_a_workspace_at_the_limits_of_contract_9_are_computed_within_the_hosts_wait()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        long started = TimeProvider.System.GetTimestamp();
        Generate(grant.RootPath);
        TimeSpan generated = TimeProvider.System.GetElapsedTime(started);
        await using ContainedToolHost toolHost = await ContainedToolHost.StartAsync(fixture, grant, ContainmentTier.ReadOnly);

        (WorkspaceRevisionResultBody[] content, double[] contentSeconds, double[] contentSilences) = await MeasureAsync(toolHost.Host, WorkspaceRevisionMode.Content);
        (WorkspaceRevisionResultBody[] stat, double[] statSeconds, double[] statSilences) = await MeasureAsync(toolHost.Host, WorkspaceRevisionMode.Stat);

        const long files = Directories * FilesPerDirectory;
        Assert.True(files * FileBytes <= 2L * 1024 * 1024 * 1024);
        Assert.All(content, revision => Assert.Equal((files, files * FileBytes, content[0].Revision), (revision.FileCount, revision.Bytes, revision.Revision)));
        Assert.All(stat, revision => Assert.Equal((files, stat[0].Revision), (revision.FileCount, revision.Revision)));
        Assert.NotEqual(content[0].Revision, stat[0].Revision);

        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "perf");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(
            Path.Combine(directory, "P4-revision.txt"),
            string.Create(
                CultureInfo.InvariantCulture,
                $"workspace_files={files}\nworkspace_bytes={files * FileBytes}\ngenerate_s={generated.TotalSeconds:F1}\n" +
                $"content_revision_s={Line(contentSeconds)}\ncontent_revision_median_s={Median(contentSeconds):F2}\n" +
                $"stat_revision_s={Line(statSeconds)}\nstat_revision_median_s={Median(statSeconds):F2}\n" +
                $"content_longest_silence_s={Line(contentSilences)}\nstat_longest_silence_s={Line(statSilences)}\n"),
            Ct);
        Assert.All(contentSilences.Concat(statSilences), seconds => Assert.True(seconds < SilenceBound.TotalSeconds, string.Create(CultureInfo.InvariantCulture, $"the tool host said nothing for {seconds:F1} s")));
        Assert.All(contentSeconds.Concat(statSeconds), seconds => Assert.True(seconds < Ceiling.TotalSeconds, string.Create(CultureInfo.InvariantCulture, $"a revision took {seconds:F1} s")));
    }

    /// <summary>
    /// Asks for the revision <see cref="Runs"/> times and times each from the request to the answer, and the longest the tool host said
    /// nothing in it: from the request, between two <c>workspace.progress</c> events, to the answer.
    /// </summary>
    private static async Task<(WorkspaceRevisionResultBody[] Revisions, double[] Seconds, double[] Silences)> MeasureAsync(HostEnd host, WorkspaceRevisionMode mode)
    {
        var revisions = new WorkspaceRevisionResultBody[Runs];
        double[] seconds = new double[Runs];
        double[] silences = new double[Runs];
        for (int run = 0; run < Runs; run++)
        {
            long started = TimeProvider.System.GetTimestamp();
            long heard = started;
            ulong id = await host.RequestAsync(ToolHostMethods.WorkspaceRevision, new WorkspaceRevisionBody(mode));
            Envelope response;
            while (true)
            {
                response = await host.ReceiveAsync();
                silences[run] = Math.Max(silences[run], TimeProvider.System.GetElapsedTime(heard).TotalSeconds);
                heard = TimeProvider.System.GetTimestamp();
                if (response is not { Kind: EnvelopeKind.Event, Method: ToolHostMethods.WorkspaceProgress })
                {
                    break;
                }

                Assert.Equal(id, response.Id);
            }

            seconds[run] = TimeProvider.System.GetElapsedTime(started).TotalSeconds;
            Assert.Equal((EnvelopeKind.Response, id), (response.Kind, response.Id));
            revisions[run] = IpcBody.Decode<WorkspaceRevisionResultBody>(response.Body);
        }

        return (revisions, seconds, silences);
    }

    /// <summary>Writes the files, each different from the others in its first bytes.</summary>
    private static void Generate(string root)
    {
        byte[] content = new byte[FileBytes];
        for (int at = 0; at < FileBytes; at += SHA256.HashSizeInBytes)
        {
            // Bytes of no pattern a file system could compress, the same in every run.
            byte[] block = SHA256.HashData(BitConverter.GetBytes(at));
            block.AsSpan(0, Math.Min(block.Length, FileBytes - at)).CopyTo(content.AsSpan(at));
        }

        for (int folder = 0; folder < Directories; folder++)
        {
            string directory = Directory.CreateDirectory(Path.Combine(root, "src", "d" + folder.ToString("D3", CultureInfo.InvariantCulture))).FullName;
            for (int file = 0; file < FilesPerDirectory; file++)
            {
                BitConverter.TryWriteBytes(content, (folder * FilesPerDirectory) + file);
                File.WriteAllBytes(Path.Combine(directory, "f" + file.ToString("D4", CultureInfo.InvariantCulture) + ".cs"), content);
            }
        }
    }

    private static double Median(double[] seconds) => seconds.Order().ElementAt(seconds.Length / 2);

    private static string Line(double[] seconds) => string.Join(',', seconds.Select(static value => value.ToString("F2", CultureInfo.InvariantCulture)));
}
