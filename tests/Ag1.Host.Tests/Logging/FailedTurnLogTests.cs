using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Secrets;
using Ag1.Host.Events;
using Ag1.Host.Logging;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Manifest;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Logging;

/// <summary>
/// A failed turn is always on record (the owner's turn of 2026-12-13 ended with only "The turn failed." and the Host's log had no line of
/// it): one line with the turn, its session and its code, and the exception's type, message (cut at 500 characters) and stack; the turn's
/// result carries the code and the words to the window and the CLI.
/// </summary>
public sealed class FailedTurnLogTests : IDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-turnlog-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public void A_defect_that_ends_a_turn_is_one_error_line_with_its_type_message_cut_and_stack()
    {
        SessionId session = SessionId.Parse("ses_0000000000000000000000000000000a");
        TurnId turn = TurnId.Parse("trn_0000000000000000000000000000000b");
        string logs = Path.Combine(_folder, "logs");
        using (HostLog log = HostLog.Open(logs, new Redactor(), TimeProvider.System))
        {
            var hub = new EventHub(head: 0) { Log = log };
            hub.OnTurnFailed(session, turn, ErrorCodes.Unspecified, "A fault in AG1 Sharp itself stopped this turn.", Thrown(new InvalidOperationException("broke " + new string('x', 900))));
            hub.OnTurnFailed(session, turn, ErrorCodes.ProviderUnavailable, "The provider is down.", Thrown(new Ag1Exception(ErrorCodes.ProviderUnavailable, "The provider is down.")));
        }

        string[] lines = File.ReadAllLines(Path.Combine(logs, HostEnvironment.LogFileName));
        string defect = Assert.Single(lines, static line => line.Contains(" ERROR turn: ", StringComparison.Ordinal));
        Assert.Contains($"turn {turn} of session {session} failed with {ErrorCodes.Unspecified.Value}: a defect of the harness | System.InvalidOperationException", defect, StringComparison.Ordinal);
        Assert.Contains("broke " + new string('x', 494) + "…", defect, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 495), defect, StringComparison.Ordinal);
        Assert.Contains(lines, static line => line.StartsWith("    at ", StringComparison.Ordinal));
        string warned = Assert.Single(lines, static line => line.Contains(" WARN  turn: ", StringComparison.Ordinal));
        Assert.Contains($"failed with {ErrorCodes.ProviderUnavailable.Value} | Ag1.Domain.Errors.Ag1Exception", warned, StringComparison.Ordinal);
        Assert.Contains("The provider is down.", warned, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_turn_the_provider_fails_answers_its_code_and_words_is_logged_and_the_session_takes_the_next_prompt()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.End(StopReason.ToolUse),
            ModelScript.Say("Back.")));

        TurnResultBody failed = await owner.PromptAsync(session.SessionId, "Hello.");
        TurnResultBody next = await owner.PromptAsync(session.SessionId, "Again.");

        Assert.Equal((TurnOutcome.Failed, ErrorCodes.ProviderResponseMalformed.Value), (failed.Outcome, failed.ErrorCode));
        Assert.Contains("stopped for a tool call and has none", failed.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal((TurnOutcome.EndTurn, "Back."), (next.Outcome, next.FinalText));
        await bench.StopAsync();
        string written = await File.ReadAllTextAsync(Path.Combine(HostEnvironment.LogDirectory(bench.Options.DataDirectory), HostEnvironment.LogFileName), Ct);
        Assert.Contains($"turn {failed.TurnId} of session {session.SessionId} failed with {ErrorCodes.ProviderResponseMalformed.Value} | ", written, StringComparison.Ordinal);
        Assert.DoesNotContain("Hello.", written, StringComparison.Ordinal);
    }

    private static T Thrown<T>(T exception)
        where T : Exception
    {
        try
        {
            throw exception;
        }
        catch (T caught)
        {
            return caught;
        }
    }
}
