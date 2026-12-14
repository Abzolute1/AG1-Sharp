using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Ipc;
using Ag1.Testing;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// Design spec AC-3.14, ADR-03: the UI pipe is the current user's alone, one Host serves it, and nothing
/// inside a tier can open it. The last is probe N5 repeated against the real Host through the real tool path.
/// </summary>
public sealed class PipeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_pipes_access_list_holds_the_current_user_and_nobody_else()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await using var pipe = new NamedPipeClientStream(".", bench.Options.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(10_000, Ct);

        PipeSecurity security = pipe.GetAccessControl();

        PipeAccessRule rule = Assert.Single(security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<PipeAccessRule>());
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal((AccessControlType.Allow, UserPipe.CurrentUserSid()), (rule.AccessControlType, rule.IdentityReference.Value));
    }

    [Fact]
    public async Task A_client_running_as_another_user_is_refused_the_real_Hosts_pipe_and_the_user_is_not()
    {
        // AC-3.14, revision 19 (S-P3-46): an attempt the access list must refuse, with its control.
        await using HostBench bench = await HostBench.StartAsync();

        int asOtherUser = Ag1.Security.Windows.Tests.Support.OtherUser.OpenPipe(bench.Options.PipeName);
        int asUser = Ag1.Security.Windows.Tests.Support.OtherUser.OpenPipeAsSelf(bench.Options.PipeName);

        Assert.Equal((5, 0), (asOtherUser, asUser));
    }

    [Fact]
    public async Task A_second_Host_for_the_same_pipe_does_not_start()
    {
        await using HostBench bench = await HostBench.StartAsync();
        HostOptions second = bench.Options with { DataDirectory = bench.NewDirectory("second-data") };

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => HostRuntime.StartAsync(second, new FixedVerifier(), TimeProvider.System, Ct));

        Assert.Equal(ErrorCodes.HostAlreadyRunning, refused.Code);
        Assert.Throws<IOException>(() => UserPipe.CreateServer(bench.Options.PipeName, firstInstance: true));
    }

    [Fact]
    public async Task A_second_Host_on_the_same_data_folder_under_another_pipe_does_not_start_and_the_first_goes_on()
    {
        // Break-it pass, 2026-12-11: two Hosts on one data folder, as a dev and a production Host started with one AG1S data directory would be.
        await using HostBench bench = await HostBench.StartAsync();
        HostOptions second = bench.Options with { PipeName = bench.Options.PipeName + "-second" };

        Ag1Exception refused = await Assert.ThrowsAnyAsync<Ag1Exception>(() => HostRuntime.StartAsync(second, new FixedVerifier(), TimeProvider.System, Ct));

        Assert.Equal(ErrorCodes.JournalLocked, refused.Code);
        Assert.Contains("Another process is writing the journal", refused.Message, StringComparison.Ordinal);

        // The refused Host let its own pipe go.
        await UserPipe.CreateServer(second.PipeName, firstInstance: true).DisposeAsync();
        await using TestClient owner = await bench.ConnectAsync();
        Assert.NotEmpty(await bench.EventsAsync());
    }

    [Theory]
    [InlineData("read-only", ContainmentTier.ReadOnly)]
    [InlineData("autonomous", ContainmentTier.Write)]
    public async Task A_command_inside_a_tier_cannot_open_the_Hosts_pipe(string mode, ContainmentTier tier)
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        await owner.SetModeAsync(mode);
        string open =
            $"$p = New-Object System.IO.Pipes.NamedPipeClientStream('.', '{bench.Options.PipeName}', [System.IO.Pipes.PipeDirection]::InOut); "
            + "try { $p.Connect(1500); 'OPENED' } catch { 'REFUSED ' + $_.Exception.GetBaseException().GetType().Name }";
        string arguments = new System.Text.Json.Nodes.JsonObject { ["command"] = open }.ToJsonString();
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(ModelScript.Call(("c1", "shell", arguments)), ModelScript.Say("Done.")));

        await owner.PromptAsync(session.SessionId, "Try the pipe.");

        IReadOnlyList<EventPayload> events = await bench.EventsAsync();
        ToolReceipt receipt = await bench.ReceiptAsync(events.OfType<OpSucceeded>().Single().ResultDigest);
        string output = receipt.Data.GetProperty("tail").GetString()!;
        Assert.Equal(tier, events.OfType<ContainmentLaunched>().Single(launched => launched.SessionId == session.SessionId).Tier);
        Assert.StartsWith("REFUSED ", output, StringComparison.Ordinal);
        Assert.DoesNotContain("OPENED", output, StringComparison.Ordinal);

        // The control: the same pipe opens from outside a tier, which is what every client in these tests does.
        Assert.Equal(IpcProtocol.OwnerRole, (await owner.StatusAsync()).Role);
    }

    [Fact]
    public async Task What_is_not_a_hello_closes_the_connection()
    {
        await using HostBench bench = await HostBench.StartAsync();
        await using var pipe = new NamedPipeClientStream(".", bench.Options.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await pipe.ConnectAsync(10_000, Ct);

        await pipe.WriteAsync(new byte[64], Ct);
        int read = await pipe.ReadAsync(new byte[16], Ct);

        Assert.Equal(0, read);
    }

    [Fact]
    public async Task A_role_that_is_not_a_clients_is_not_served()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var pipe = new NamedPipeClientStream(".", bench.Options.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await using (pipe)
        {
            await pipe.ConnectAsync(10_000, Ct);

            await Assert.ThrowsAsync<HostCallException>(() =>
                RpcClient.ConnectAsync(pipe, IpcProtocol.ToolHostRole, "test", new SeededRandomSource(1), static _ => ValueTask.CompletedTask, Ct));
        }
    }
}
