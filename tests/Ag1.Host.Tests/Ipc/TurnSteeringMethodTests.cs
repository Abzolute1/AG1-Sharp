using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

public sealed class TurnSteeringMethodTests
{
    private const string Words = "Could you also give me a quick status update?";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_owner_can_update_a_busy_turn_over_the_same_pipe_and_stop_always_wins_over_a_waiting_message(bool stop)
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await bench.GrantAsync(root);
        TestClient owner = await bench.ConnectAsync();
        await owner.SubscribeAsync();
        TestClient other = await bench.ConnectAsync();
        TestClient automation = await bench.ConnectAsync(IpcProtocol.AutomationRole);
        string script = HostBench.Script(
            ModelScript.Call(("wait", "shell", "{\"command\":\"Set-Content -LiteralPath ready.txt -Value ready; while (-not (Test-Path go.txt)) { Start-Sleep -Milliseconds 100 }\"}")),
            ModelScript.Say("The checks finished."));
        SessionInfoBody session = await owner.CreateSessionAsync((await bench.Grants.ListAsync(Ct))[0].WorkspaceId, script);
        Task<TurnResultBody> running = owner.PromptAsync(session.SessionId, "Start the checks.");
        await HostBench.FileCreatedAsync(root, "ready.txt");
        var update = new TurnSteerBody(session.SessionId, Assert.Single((await bench.EventsAsync()).OfType<TurnStarted>()).TurnId, Words);
        Task<TurnSteerResultBody> Send(TestClient client, TurnSteerBody body) => client.CallAsync<TurnSteerBody, TurnSteerResultBody>(UiMethods.TurnSteer, body);

        Task<TurnSteerResultBody>[] attempts;
        try
        {
            HostCallException refused = await Assert.ThrowsAsync<HostCallException>(() => Send(automation, update));
            Assert.Equal(ErrorCodes.RoleNotPermitted.Value, refused.Code);
            Assert.False((await Send(owner, update with { TurnId = new TurnId(2) })).Recorded);
            HostCallException empty = await Assert.ThrowsAsync<HostCallException>(() => Send(owner, update with { Text = "  " }));
            Assert.Equal(ErrorCodes.TextMalformed.Value, empty.Code);

            // The first responder proves one update is waiting while the tool still runs.
            // This avoids inferring arrival order from a delay or the speed of the machine.
            attempts = [Send(owner, update), Send(other, update)];
            Task<TurnSteerResultBody> refusedAttempt = await Task.WhenAny(attempts).WaitAsync(TimeSpan.FromSeconds(20), Ct);
            Assert.False((await refusedAttempt).Recorded);
            Assert.False(running.IsCompleted);
            Assert.DoesNotContain((await bench.EventsAsync()).OfType<ContextRecorded>(), static item => item.SteeredAfter is not null);
            if (stop)
            {
                Assert.True((await owner.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(session.SessionId))).Stopped);
                Assert.Equal(TurnOutcome.Cancelled, (await running).Outcome);
            }
        }
        finally
        {
            await File.WriteAllTextAsync(Path.Combine(root, "go.txt"), "go", Ct);
        }

        TurnSteerResultBody[] delivered = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal(stop ? 0 : 1, delivered.Count(static result => result.Recorded));
        TurnResultBody result = await running;
        Assert.Equal(update.TurnId, result.TurnId);
        Assert.Equal(stop ? TurnOutcome.Cancelled : TurnOutcome.EndTurn, result.Outcome);
        Assert.False((await Send(owner, update)).Recorded);
        ConversationBody read = await other.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 10));
        ConversationTurnBody only = Assert.Single(read.Turns);
        Assert.Equal("Start the checks.", only.Prompt);
        Assert.Equal(stop ? null : Words, only.Answers[0].Steering);
        if (!stop)
        {
            Assert.Equal(2, only.Answers.Count);
            Assert.Equal("The checks finished.", only.Answers[1].Text);
            Assert.Null(only.Answers[1].Steering);
        }
    }
}
