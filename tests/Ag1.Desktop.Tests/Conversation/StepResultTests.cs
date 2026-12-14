using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The work list's rows against a scripted Host (2026-12-03): a running command says what the model said it is for (<c>turn.tool</c>'s
/// <c>Description</c>), the command itself in its opened row; and an opened command, search or read shows what it gave, read on demand
/// through <c>conversation.result</c> for exactly its turn, request and id, its pages joined: a command's end of output with how it
/// ended in words, a search's hits by file and line, a read's lines by number, the first few until "Show more", while it is read a line
/// that says so, and a read the Host refuses said in the row and tried again on the next opening. The Host's turns are test data.
/// </summary>
public sealed class StepResultTests
{
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000b");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000b");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_running_command_is_said_in_the_models_own_words_and_the_command_moves_into_its_opened_row()
    {
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(static script => script.Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: true)], More: false)));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);

        // While it runs, the live line says so; its group has nothing done to say yet and draws no row.
        conversation.OnEvent(Tool(new TurnToolBody(Session, First, "shell", "started", "dotnet test tests/Parser.Tests", Description: "run the parser's tests.")));
        Assert.Empty(ui.Read(() => Rows(conversation)));
        Assert.StartsWith("Running ", ui.Read(() => conversation.Transcript.Blocks.OfType<StatusBlock>().Single().Head), StringComparison.Ordinal);

        // Its end keeps the model's words, the command in its opened row.
        conversation.OnEvent(Tool(new TurnToolBody(Session, First, "shell", "done")));
        WorkRow described = ui.Read(() => Rows(conversation)[0]);
        Assert.Equal(("Run the parser's tests", "dotnet test tests/Parser.Tests", false), ui.Read(() => (described.Text, described.Code, described.IsRunning)));

        // Without a description the row keeps its plain rendering of the command.
        conversation.OnEvent(Tool(new TurnToolBody(Session, First, "shell", "started", "dotnet build")));
        WorkRow plain = ui.Read(() => Rows(conversation)[1]);
        Assert.Equal((WorkWords.Sentence("shell", "dotnet build", string.Empty, running: true), "dotnet build"), ui.Read(() => (plain.Text, plain.Code)));
    }

    [Fact]
    public async Task An_opened_command_shows_the_end_of_its_output_and_how_it_ended_read_page_by_page_for_exactly_its_call()
    {
        string output = string.Join('\n', Enumerable.Range(1, 30).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line}")));
        string data = $$"""{"shell":"pwsh","exitCode":1,"timedOut":false,"outputLimit":false,"outputBytes":300,"outputSha256":"00","tail":"{{JsonEncodedText.Encode(output + "\n")}}"}""";
        int cut = data.Length / 2;
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: false)], More: false))
            .Answer<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, read => Task.FromResult(read.Offset == 0
                ? Result(read, "shell", data[..cut], data.Length, next: cut)
                : Result(read, "shell", data[cut..], data.Length, offset: cut))));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        WorkRow command = ui.Read(() => Rows(conversation)[0]);

        ui.Post(command.Toggle);
        await command.Reading;

        Assert.Equal(("Checked the parser", "dotnet test", WorkResultState.Shown), (command.Text, command.Code, command.ResultState));
        Assert.Equal("Failed, exit code 1", command.ResultHeading);
        Assert.Equal(Enumerable.Range(11, 20).Select(static line => "line " + line.ToString(CultureInfo.InvariantCulture)), command.ResultLines.Select(static line => line.Text), StringComparer.Ordinal);
        Assert.Equal("Show 10 earlier lines", command.ResultMore);
        ui.Post(command.ToggleResultLines);
        Assert.Equal((30, "Show fewer lines"), (command.ResultLines.Count, command.ResultMore));
        Assert.All(command.ResultLines, static line => Assert.Empty(line.Place));

        IReadOnlyList<CallResultReadBody> asked = host.Bodies<CallResultReadBody>(UiMethods.ConversationResult);
        Assert.Equal(new (SessionId, string, TurnId?, int?, int)[] { (Session, "c1", First, 1, 0), (Session, "c1", First, 1, cut) }, asked.Select(static read => (read.SessionId, read.CallId, read.TurnId, read.Request, read.Offset)));

        // Closed and opened again, it is not read again.
        ui.Post(command.Toggle);
        ui.Post(command.Toggle);
        Assert.Equal(2, host.Count(UiMethods.ConversationResult));
    }

    [Fact]
    public async Task An_opened_search_lists_its_hits_by_file_and_line_and_an_opened_read_its_lines_by_number()
    {
        const string hits = """
            {"matches":[{"file":"src/Parser.cs","line":12,"text":"ErrorCode.Missing","isContext":false},{"file":"src/Parser.cs","line":40,"text":"ErrorCode.Extra","isContext":false},{"file":"src/Lexer.cs","line":7,"text":"ErrorCode.Bad","isContext":false}],"filesSearched":14,"filesSkipped":0,"truncated":false,"output":"content"}
            """;
        const string lines = """
            {"path":"NOTES.md","sha256":"00","bytes":40,"firstLine":1,"lineCount":3,"totalLines":3,"truncated":false,"nextOffset":null,"text":"     1\t# Notes\n     2\t\n     3\t- call the plumber\n"}
            """;
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: false)], More: false))
            .Answer<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, read => Task.FromResult(read.CallId switch
            {
                "c2" => Result(read, "grep", hits, hits.Length),
                _ => Result(read, "read", lines, lines.Length),
            })));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        (WorkRow search, WorkRow read) = ui.Read(() => (Rows(conversation)[1], Rows(conversation)[2]));

        ui.Post(search.Toggle);
        ui.Post(read.Toggle);
        await Task.WhenAll(search.Reading, read.Reading);

        Assert.Equal(("3 matches in 2 files", string.Empty), (search.ResultHeading, search.ResultMore));
        Assert.Equal([new WorkResultLine("src/Parser.cs:12", "ErrorCode.Missing"), new WorkResultLine("src/Parser.cs:40", "ErrorCode.Extra"), new WorkResultLine("src/Lexer.cs:7", "ErrorCode.Bad")], search.ResultLines);
        Assert.Equal("All 3 lines", read.ResultHeading);
        Assert.Equal([new WorkResultLine("1", "# Notes"), new WorkResultLine("2", string.Empty), new WorkResultLine("3", "- call the plumber")], read.ResultLines);
    }

    [Fact]
    public async Task While_a_result_is_read_the_row_says_so_and_one_the_Host_refuses_is_said_and_read_again_on_the_next_opening()
    {
        var held = new TaskCompletionSource<CallResultBody>(TaskCreationOptions.RunContinuationsAsynchronously);
        int asked = 0;
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer(UiMethods.ConversationRead, new ConversationBody([Turn(open: false)], More: false))
            .Answer<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, read => Interlocked.Increment(ref asked) == 1
                ? held.Task
                : Task.FromResult(Result(read, "read", "{\"firstLine\":0,\"lineCount\":0,\"totalLines\":0,\"text\":\"\"}", 52))));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(Ct);
        WorkRow read = ui.Read(() => Rows(conversation)[2]);

        ui.Post(read.Toggle);
        Assert.Equal((WorkResultState.Loading, "Reading what it gave…"), ui.Read(() => (read.ResultState, read.ResultHeading)));
        held.SetException(new HostCallException("AG1-TEST-001", "scripted refusal"));
        await read.Reading;
        Assert.Equal(WorkResultState.Failed, read.ResultState);
        Assert.Equal("What this step gave could not be read. Scripted refusal.", read.ResultNote);

        // A step that never ran has nothing to read; the refused one is read again when it is opened again.
        WorkRow denied = ui.Read(() => Rows(conversation)[3]);
        ui.Post(denied.Toggle);
        Assert.Equal(WorkResultState.None, denied.ResultState);
        ui.Post(read.Toggle);
        ui.Post(read.Toggle);
        await read.Reading;
        Assert.Equal((WorkResultState.Shown, "The file is empty", 2), (read.ResultState, read.ResultHeading, host.Count(UiMethods.ConversationResult)));
    }

    [Theory]
    [InlineData("""{"exitCode":0,"tail":"ok\n"}""", "Finished", "")]
    [InlineData("""{"exitCode":null,"timedOut":true,"tail":""}""", "Stopped: it ran past its time limit", "It wrote nothing.")]
    [InlineData("""{"exitCode":2,"outputLimit":true,"tail":"a\nb"}""", "Failed, exit code 2", "It wrote more than a step keeps; the end of it shows here.")]
    public void A_commands_end_is_said_in_words(string data, string heading, string note)
    {
        WorkResult result = WorkResults.Of("shell", data)!;

        Assert.Equal((heading, note), (result.Heading, result.Note));
        Assert.Null(WorkResults.Of("shell", "{\"exitCode\":"));
    }

    private static IReadOnlyList<WorkRow> Rows(ConversationViewModel conversation) => [.. conversation.Transcript.Blocks.OfType<WorkBlock>().SelectMany(static block => block.Rows)];

    private static Envelope Tool(TurnToolBody body) => new(EnvelopeKind.Event, 0, UiMethods.TurnTool, IpcBody.Encode(body));

    private static CallResultBody Result(CallResultReadBody read, string tool, string text, int length, int? next = null, int offset = 0) =>
        new(Session, First, read.Request ?? 1, read.CallId, tool, CallOutcomes.Done, text, offset, length, next);

    /// <summary>The turn: a command, a search and a read the first request made, and a write that was not allowed.</summary>
    private static ConversationTurnBody Turn(bool open) => new(
        First,
        Seq: 10,
        "Check the parser.",
        PromptTruncated: false,
        open ? [] :
        [
            new ConversationAnswerBody(1, string.Empty, false, string.Empty, false, ["shell", "grep", "read", "write"], StopReason.ToolUse, 10, 10, 100,
            [
                new ConversationCallBody("c1", "shell", "dotnet test", """{"command":"dotnet test","description":"Checked the parser"}""", CallOutcomes.Done, Level: CallLevels.Complete),
                new ConversationCallBody("c2", "grep", "ErrorCode", """{"pattern":"ErrorCode"}""", CallOutcomes.Done, Level: CallLevels.Complete),
                new ConversationCallBody("c3", "read", "NOTES.md", """{"path":"NOTES.md"}""", CallOutcomes.Done, Level: CallLevels.Complete),
                new ConversationCallBody("c4", "write", "NOTES.md", """{"path":"NOTES.md","content":"x"}""", CallOutcomes.Denied, "Not in this mode."),
            ]),
            new ConversationAnswerBody(2, "Done.", false, string.Empty, false, [], StopReason.EndTurn, 10, 10, 100),
        ],
        open ? null : TurnOutcome.EndTurn,
        open ? null : 12,
        open ? null : 2_000);
}
