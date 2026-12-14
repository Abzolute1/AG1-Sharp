using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Providers.Recorder;

/// <summary>
/// The Host's recording (P5.4 contract 11; plan revision 66, design notes C3 and C5):
/// <c>AG1S_RECORD</c> names the record directory, which the Host creates at start or does not start; each session it
/// creates or loads is recorded in a new <c>&lt;sessionId&gt;-&lt;n&gt;.jsonl</c> from its first request; without a
/// record directory nothing is written.
/// </summary>
public sealed class RecordingHostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_record_directory_is_AG1S_RECORD_as_a_full_path_and_none_when_it_is_empty()
    {
        Assert.Equal("AG1S_RECORD", HostEnvironment.RecordVariable);
        Assert.Equal(Path.GetFullPath("records"), HostOptions.FromEnvironment(static name => string.Equals(name, HostEnvironment.RecordVariable, StringComparison.Ordinal) ? "records" : null).RecordDirectory);
        Assert.Null(HostOptions.FromEnvironment(static name => string.Equals(name, HostEnvironment.RecordVariable, StringComparison.Ordinal) ? " " : null).RecordDirectory);
        Assert.Null(HostOptions.FromEnvironment(static _ => null).RecordDirectory);
    }

    [Fact]
    public async Task Each_session_the_Host_creates_or_loads_is_recorded_in_a_new_file_from_its_first_request()
    {
        await using HostBench bench = await HostBench.StartAsync(record: true);
        string records = bench.Options.RecordDirectory!;
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One.")));
        Assert.Empty(Directory.GetFiles(records));
        await owner.PromptAsync(session.SessionId, "first");

        string firstPath = Path.Combine(records, $"{session.SessionId}-1.jsonl");
        string firstText = await File.ReadAllTextAsync(firstPath, Ct);
        TranscriptEntry first = Assert.Single(Transcript.Parse(firstText).Entries);
        Assert.Equal(ModelScript.Say("One."), first.Respond);
        Assert.NotNull(first.ExpectRequestDigest);

        await bench.RestartAsync();
        TestClient again = await bench.ConnectAsync();
        await again.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(session.SessionId));
        TurnResultBody result = await again.PromptAsync(session.SessionId, "second");

        // The loaded session has no transcript and this build no provider: the request fails as it did, and is recorded.
        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderUnavailable.Value), (result.Outcome, result.ErrorCode));
        TranscriptEntry second = Assert.Single(Transcript.Parse(await File.ReadAllTextAsync(Path.Combine(records, $"{session.SessionId}-2.jsonl"), Ct)).Entries);
        Assert.Empty(second.Respond);
        Assert.Equal(firstText, await File.ReadAllTextAsync(firstPath, Ct));
        Assert.Equal(2, Directory.GetFiles(records).Length);
    }

    [Fact]
    public async Task Without_a_record_directory_nothing_is_recorded()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Say("One.")));
        await owner.PromptAsync(session.SessionId, "first");

        Assert.Null(bench.Options.RecordDirectory);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(bench.Options.DataDirectory)!, "*.jsonl", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task A_Host_whose_record_directory_cannot_be_created_does_not_start_and_creates_nothing()
    {
        string container = TestManifest.CreateFolder("ag1s-record-");
        try
        {
            string blocker = Path.Combine(container, "a file");
            await File.WriteAllBytesAsync(blocker, [], Ct);
            var options = new HostOptions(
                Path.Combine(container, "data"), $"ag1s-test-{Environment.ProcessId}-record", AppContext.BaseDirectory, ProbeToolchain.Directory, Offline: true, "test-host", Path.Combine(blocker, "records"))
            {
                Containers = Ag1.Testing.Containment.NoContainers.Instance,
            };

            Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => HostRuntime.StartAsync(options, new FixedVerifier(), TimeProvider.System, Ct));

            Assert.Equal(ErrorCodes.TranscriptRecordFailed, refused.Code);
            Assert.False(Directory.Exists(options.DataDirectory));
        }
        finally
        {
            TestManifest.DeleteFolder(container);
        }
    }
}
