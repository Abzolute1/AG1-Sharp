using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Server;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;

namespace Ag1.ToolHost.Tests.Server;

/// <summary>design spec §7.5: the Host ↔ ToolHost channel — handshake, the four methods, and what ends it.</summary>
public sealed class ProtocolTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public void Dispose() => _bench.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_tool_host_says_hello_as_a_tool_host_and_answers_a_ping_after_the_handshake()
    {
        await using var toolHost = new InProcessToolHost(_bench);

        Hello hello = await toolHost.Host.HandshakeAsync();
        Envelope pong = await toolHost.Host.CallAsync(ToolHostMethods.Ping);

        Assert.Equal((IpcProtocol.Name, IpcProtocol.ToolHostRole, "test-1.0"), (hello.Protocol, hello.Role, hello.BuildId));
        Assert.Contains(IpcProtocol.Version, hello.Versions);
        Assert.Equal((ToolHostMethods.Pong, null), (pong.Method, pong.Body));
    }

    [Fact]
    public async Task Tool_execute_is_answered_by_output_events_and_one_result_under_the_requests_id()
    {
        _bench.Files.Write("notes.txt", "alpha\nbeta\n");
        await using var toolHost = new InProcessToolHost(_bench);
        await toolHost.Host.HandshakeAsync();

        ToolRun read = await toolHost.Host.ExecuteAsync("read", """{"path":"notes.txt"}""");
        ToolRun write = await toolHost.Host.ExecuteAsync("write", """{"path":"new.txt","content":"x\n","expectedSha256":"absent"}""");

        Assert.Equal((ToolStatus.Succeeded, "     1\talpha\n     2\tbeta\n"), (read.Status, read.Data<ReadData>().Text));
        Assert.Empty(read.Streams);
        Assert.Equal(ToolStatus.Succeeded, write.Status);
        Assert.Equal("--- /dev/null\n+++ b/new.txt\n@@ -0,0 +1,1 @@\n+x\n", Encoding.UTF8.GetString(write.Streams[ToolStreams.Diff]));
        Assert.Equal("x\n", Encoding.UTF8.GetString(_bench.Bytes("new.txt")));
    }

    [Fact]
    public async Task Tool_cancel_is_acknowledged_and_the_running_tool_ends_cancelled()
    {
        await using var toolHost = new InProcessToolHost(_bench);
        await toolHost.Host.HandshakeAsync();
        ToolExecuteBody call = toolHost.Host.NewCall("shell", """{"command":"Write-Output 'running'; Start-Sleep -Seconds 120"}""");
        ulong cancelId = 0;
        toolHost.Host.OnOutput = async _ => cancelId = cancelId == 0 ? await toolHost.Host.RequestAsync(ToolHostMethods.Cancel, new ToolCancelBody(call.OpId)) : cancelId;
        var others = new List<Envelope>();

        ToolRun run = await toolHost.Host.CompleteAsync(await toolHost.Host.RequestAsync(ToolHostMethods.Execute, call), others.Add);
        if (others.Count == 0)
        {
            others.Add(await toolHost.Host.ReceiveAsync());
        }

        Assert.Equal((ToolStatus.Cancelled, ErrorCodes.ToolCancelled.Value), (run.Status, run.ErrorCode));
        Envelope ack = Assert.Single(others);
        Assert.Equal((EnvelopeKind.Response, cancelId, ToolHostMethods.Ack), (ack.Kind, ack.Id, ack.Method));

        // Cancelling an operation that is not running is acknowledged all the same.
        ulong late = await toolHost.Host.RequestAsync(ToolHostMethods.Cancel, new ToolCancelBody(new OperationId(999)));
        Assert.Equal((late, ToolHostMethods.Ack), ((await toolHost.Host.ReceiveAsync()).Id, ToolHostMethods.Ack));
    }

    [Fact]
    public async Task Workspace_revision_is_one_digest_over_the_files_that_changes_when_they_do()
    {
        _bench.Files.Write("a.txt", "one");
        _bench.Files.Write(Path.Combine("src", "b.txt"), "two");
        _bench.Files.Write(Path.Combine(".git", "HEAD"), "ref");
        await using var toolHost = new InProcessToolHost(_bench);
        await toolHost.Host.HandshakeAsync();

        WorkspaceRevisionResultBody content = await RevisionAsync(toolHost.Host, WorkspaceRevisionMode.Content);
        WorkspaceRevisionResultBody again = await RevisionAsync(toolHost.Host, WorkspaceRevisionMode.Content);
        WorkspaceRevisionResultBody stat = await RevisionAsync(toolHost.Host, WorkspaceRevisionMode.Stat);
        _bench.Files.Write("a.txt", "ONE");
        WorkspaceRevisionResultBody changedContent = await RevisionAsync(toolHost.Host, WorkspaceRevisionMode.Content);
        _bench.Files.Write("a.txt", "longer");
        WorkspaceRevisionResultBody changedStat = await RevisionAsync(toolHost.Host, WorkspaceRevisionMode.Stat);

        Assert.Equal((2L, 6L), (content.FileCount, content.Bytes));
        Assert.Equal(content, again);
        Assert.NotEqual(content.Revision, stat.Revision);
        Assert.NotEqual(content.Revision, changedContent.Revision);
        Assert.NotEqual(stat.Revision, changedStat.Revision);
        Assert.Equal((2L, 9L), (changedStat.FileCount, changedStat.Bytes));
    }

    [Theory]
    [InlineData("tool.delete")]
    [InlineData("session.create")]
    [InlineData("pong")]
    public async Task A_method_the_tool_host_does_not_have_is_answered_with_an_error_and_ends_it(string method)
    {
        await using var toolHost = new InProcessToolHost(_bench);
        await toolHost.Host.HandshakeAsync();

        await toolHost.Host.SendAsync(new Envelope(EnvelopeKind.Request, 5, method));
        Envelope error = await toolHost.Host.ReceiveAsync();

        Assert.Equal(EnvelopeKind.Error, error.Kind);
        Assert.Equal(ErrorCodes.UnknownKindOrMethod.Value, IpcBody.Decode<ErrorBody>(error.Body).Code);
        Assert.Equal(ToolHostServer.ExitProtocol, await toolHost.Exit.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    [Fact]
    public async Task Anything_but_a_request_and_a_body_that_does_not_match_its_schema_end_the_tool_host()
    {
        await using var notARequest = new InProcessToolHost(_bench);
        await notARequest.Host.HandshakeAsync();
        await notARequest.Host.SendAsync(new Envelope(EnvelopeKind.Event, 1, ToolHostMethods.Output));
        await using var badBody = new InProcessToolHost(_bench);
        await badBody.Host.HandshakeAsync();
        await badBody.Host.RequestAsync(ToolHostMethods.Execute, new ToolCancelBody(new OperationId(1)));

        Assert.Equal(ErrorCodes.UnknownKindOrMethod.Value, IpcBody.Decode<ErrorBody>((await notARequest.Host.ReceiveAsync()).Body).Code);
        Assert.Equal(ErrorCodes.EnvelopeInvalid.Value, IpcBody.Decode<ErrorBody>((await badBody.Host.ReceiveAsync()).Body).Code);
        Assert.Equal(ToolHostServer.ExitProtocol, await notARequest.Exit.WaitAsync(TimeSpan.FromSeconds(30), Ct));
        Assert.Equal(ToolHostServer.ExitProtocol, await badBody.Exit.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    [Fact]
    public async Task A_peer_that_is_not_a_host_is_refused_in_the_handshake()
    {
        await using var toolHost = new InProcessToolHost(_bench);

        await toolHost.Host.HandshakeAsync(IpcProtocol.OwnerRole);
        Envelope error = await toolHost.Host.ReceiveAsync();

        Assert.Equal(ErrorCodes.EnvelopeInvalid.Value, IpcBody.Decode<ErrorBody>(error.Body).Code);
        Assert.Equal(ToolHostServer.ExitProtocol, await toolHost.Exit.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    [Fact]
    public async Task When_the_host_closes_the_channel_the_tool_host_stops_what_is_running_and_exits_cleanly()
    {
        await using var toolHost = new InProcessToolHost(_bench);
        await toolHost.Host.HandshakeAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        toolHost.Host.OnOutput = _ =>
        {
            started.TrySetResult();
            return Task.CompletedTask;
        };
        ulong id = await toolHost.Host.RequestAsync(ToolHostMethods.Execute, toolHost.Host.NewCall("shell", """{"command":"Write-Output 'running'; Start-Sleep -Seconds 120"}"""));
        Task<ToolRun> run = toolHost.Host.CompleteAsync(id);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        await toolHost.CloseAsync();

        Assert.Equal(ToolHostServer.ExitClosed, await toolHost.Exit.WaitAsync(TimeSpan.FromSeconds(30), Ct));
        Assert.Equal(ToolStatus.Cancelled, (await run.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Status);
    }

    [Fact]
    public async Task An_operation_that_is_already_running_cannot_be_started_again()
    {
        await using var toolHost = new InProcessToolHost(_bench);
        await toolHost.Host.HandshakeAsync();
        ToolExecuteBody call = toolHost.Host.NewCall("shell", """{"command":"Write-Output 'running'; Start-Sleep -Seconds 120"}""");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        toolHost.Host.OnOutput = _ =>
        {
            started.TrySetResult();
            return Task.CompletedTask;
        };
        ulong first = await toolHost.Host.RequestAsync(ToolHostMethods.Execute, call);
        var errors = new List<Envelope>();
        Task<ToolRun> run = toolHost.Host.CompleteAsync(first, errors.Add);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        await toolHost.Host.RequestAsync(ToolHostMethods.Execute, call);

        Assert.Equal(ToolStatus.Cancelled, (await run.WaitAsync(TimeSpan.FromSeconds(30), Ct)).Status);
        Assert.Equal(ErrorCodes.EnvelopeInvalid.Value, IpcBody.Decode<ErrorBody>(Assert.Single(errors).Body).Code);
        Assert.Equal(ToolHostServer.ExitProtocol, await toolHost.Exit.WaitAsync(TimeSpan.FromSeconds(30), Ct));
    }

    [Fact]
    public async Task The_manifest_is_answered_and_a_revision_that_cannot_be_given_is_refused_with_its_code()
    {
        _bench.Files.Write(Path.Combine("tests", "A.Tests.csproj"), "t");
        _bench.Files.Write("README.md", "r");
        await using var toolHost = new InProcessToolHost(_bench);
        await toolHost.Host.HandshakeAsync();

        ulong id = await toolHost.Host.RequestAsync(ToolHostMethods.WorkspaceManifest, new WorkspaceManifestBody(["**/*Tests.csproj"]));
        Envelope response = await toolHost.Host.ReceiveAsync();
        Assert.Equal((EnvelopeKind.Response, id, ToolHostMethods.WorkspaceManifest), (response.Kind, response.Id, response.Method));
        WorkspaceManifestResultBody manifest = IpcBody.Decode<WorkspaceManifestResultBody>(response.Body);
        Assert.Equal(("tests/A.Tests.csproj", 1L, 1L), (Assert.Single(manifest.Files).Path, manifest.FileCount, manifest.Bytes));

        // An ignore file that cannot be used: the revision is refused, with its code, and the tool host goes on.
        Directory.CreateDirectory(Path.Combine(_bench.Files.Root, ".ag1s"));
        _bench.Put(Path.Combine(".ag1s", "ignore"), [0xFF]);
        ulong refused = await toolHost.Host.RequestAsync(ToolHostMethods.WorkspaceRevision, new WorkspaceRevisionBody(WorkspaceRevisionMode.Content));
        Envelope error = await toolHost.Host.ReceiveAsync();
        Assert.Equal((EnvelopeKind.Error, refused, ErrorCodes.IgnoreFileInvalid.Value), (error.Kind, error.Id, IpcBody.Decode<ErrorBody>(error.Body).Code));
        Assert.Equal(ErrorCodes.IgnoreFileInvalid.Value, IpcBody.Decode<ErrorBody>((await ManifestErrorAsync(toolHost.Host)).Body).Code);
    }

    private static async Task<Envelope> ManifestErrorAsync(HostEnd host)
    {
        ulong id = await host.RequestAsync(ToolHostMethods.WorkspaceManifest, new WorkspaceManifestBody(["**/*.cs"]));
        Envelope error = await host.ReceiveAsync();
        Assert.Equal((EnvelopeKind.Error, id), (error.Kind, error.Id));
        return error;
    }

    private static async Task<WorkspaceRevisionResultBody> RevisionAsync(HostEnd host, WorkspaceRevisionMode mode)
    {
        ulong id = await host.RequestAsync(ToolHostMethods.WorkspaceRevision, new WorkspaceRevisionBody(mode));
        Envelope response = await host.ReceiveAsync();
        Assert.Equal((EnvelopeKind.Response, id, ToolHostMethods.WorkspaceRevision), (response.Kind, response.Id, response.Method));
        return IpcBody.Decode<WorkspaceRevisionResultBody>(response.Body);
    }
}
