using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// The session of the approved board (Session-v11), as a scripted Host serves it: three folders with four sessions, the open one
/// "Tidy the notes" running with a turn whose work reads two files, searches, checks the tree and edits <c>NOTES.md</c>, its answer,
/// and <c>dotnet test</c> running; its todo list, a worker, a background task and its context. All of it is test data.
/// </summary>
internal sealed class BoardScene
{
    private static readonly UuidV7IdSource Ids = new(TimeProvider.System);

    public BoardScene(DateTimeOffset now)
    {
        Now = now;
        Notes = new WorkspaceInfoBody(WorkspaceId.New(Ids), @"C:\Users\you\notes");
        Code = new WorkspaceInfoBody(WorkspaceId.New(Ids), @"C:\Users\you\ag1");
        Site = new WorkspaceInfoBody(WorkspaceId.New(Ids), @"C:\Users\you\site");
        Tidy = SessionId.New(Ids);
        Parser = SessionId.New(Ids);
        Journal = SessionId.New(Ids);
        Tokenizer = SessionId.New(Ids);
        Release = SessionId.New(Ids);
        Turn = TurnId.New(Ids);
    }

    public DateTimeOffset Now { get; }

    public WorkspaceInfoBody Notes { get; private set; }

    public WorkspaceInfoBody Code { get; }

    public WorkspaceInfoBody Site { get; }

    public SessionId Tidy { get; }

    public SessionId Parser { get; }

    public SessionId Journal { get; }

    public SessionId Tokenizer { get; }

    public SessionId Release { get; }

    public TurnId Turn { get; }

    /// <summary>The edit of <c>NOTES.md</c>, as the model sent it.</summary>
    public static string NotesEdit => """{"path":"NOTES.md","edits":[{"oldText":"# Notes\n\n## 2026-11-27\n- buy paint for the hall\n\n## 2026-11-28\n- call the plumber\n","newText":"# Notes\n\n## Summary\nTwelve notes, newest first.\nThree have no date and sit under Undated.\nThe plumber comes first.\nPaint for the hall is next.\nNothing was dropped.\n\n## 2026-11-28\n- Call the plumber about the upstairs tap\n\n## 2026-11-27\n- Buy paint for the hall\n"}]}""";

    /// <summary>Sets <paramref name="host"/> up to serve the scene.</summary>
    public void Serve(ScriptedHost host)
    {
        // The notes folder is a real one; the Host lists it as a Git checkout on main, so that the panel's Environment shows its branch.
        string notes = Path.Combine(Path.GetDirectoryName(host.DataDirectory)!, "notes");
        Directory.CreateDirectory(notes);
        Notes = Notes with { RootPath = notes };
        host.Answer(UiMethods.HostStatus, new HostStatusBody("scripted", Environment.ProcessId, IpcProtocol.OwnerRole, 1, 120, 5, Offline: true, Setup: new HostSetupBody(ModelReady: true, 4, ["anthropic"], ["llama-server"], FolderGranted: true, "qwen")))
            .Answer(UiMethods.EventsSubscribe, new SubscribedBody(120))
            .Answer(UiMethods.WorkspaceList, new WorkspaceListBody([Notes, Code, Site]))
            .Answer(UiMethods.SessionList, new SessionListBody(Sessions()))
            .Answer(UiMethods.PolicyGet, new PolicyBody(Ag1.Domain.Policy.SessionMode.Standard, [], "1", Levels: ["standard", "full-access", "locked-down"]))
            .Answer(UiMethods.ModelList, Models())
            .Answer(UiMethods.ConversationRead, new ConversationBody([TidyTurn()], More: false))
            .Answer(UiMethods.TaskRead, new TaskBody([new TaskTodoBody("Read the notes", "done"), new TaskTodoBody("Sort them by date", "done"), new TaskTodoBody("Run the tests", "inProgress")], []))
            .Answer(UiMethods.WorkRead, new WorkBody(
                [new WorkerBody("sub_1", "explore", "Find the dated notes", WorkStates.Running, Now.AddSeconds(-42)), new WorkerBody("sub_2", "review", "Check the summary", WorkStates.Done, Now.AddMinutes(-3), Now.AddMinutes(-2))],
                [new BackgroundTaskBody("job_1", "npm run watch", WorkStates.Running, Now.AddSeconds(-190))]))
            .Answer(ContextMethods.Read, Context())
            .Answer(ContextMethods.ModeRead, new ContextModeBody("auto", "default"))
            .Answer(AgentMethods.Read, new SessionSettingsBody(4, 4, Tidy, Running: 1))
            .Answer<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, static asked => new SecretStatusBody(asked.Kind, asked.Name, Present: false))
            .Answer(UiMethods.ProviderList, new ProviderListBody([]));
    }

    public IReadOnlyList<SessionInfoBody> Sessions() =>
    [
        new(Release, Site.WorkspaceId, "closed", false, Run: SessionRunStates.Idle, Title: "Write the release notes", LastActivityUtc: Now.AddDays(-9)),
        new(Tokenizer, Code.WorkspaceId, "active", false, Run: SessionRunStates.Idle, Title: "Port the tokenizer tests to xUnit v3", LastActivityUtc: Now.AddDays(-2)),
        new(Journal, Code.WorkspaceId, "active", false, Run: SessionRunStates.Idle, Title: "Review the journal migration", LastActivityUtc: Now.AddHours(-2)),
        new(Parser, Code.WorkspaceId, "active", false, Run: SessionRunStates.NeedsApproval, Title: "Fix the parser's error codes", LastActivityUtc: Now.AddMinutes(-1), Asking: true),
        new(Tidy, Notes.WorkspaceId, "active", false, Run: SessionRunStates.Running, Title: "Tidy the notes", LastActivityUtc: Now.AddMinutes(-4), Busy: true, Agents: 4, AgentsRunning: 1, Repository: true, Branch: "main"),
    ];

    /// <summary>The open turn: two reads, a search, a check of the tree and an edit, the answer, and the tests running.</summary>
    public ConversationTurnBody TidyTurn() => new(
        Turn,
        100,
        "Sort the notes by date and put a five-line summary on top. Run the tests when you're done.",
        PromptTruncated: false,
        [
            Answer(1, string.Empty, ("c1", "read", "NOTES.md", """{"path":"NOTES.md"}""", "done"), ("c2", "read", "notes/2026-11.md", """{"path":"notes/2026-11.md"}""", "done")),
            Answer(2, string.Empty, ("c3", "grep", "^## \\d{4}", """{"pattern":"^## \\d{4}","description":"Found the dated headings in both files"}""", "done"), ("c4", "shell", "git status --short", """{"command":"git status --short","description":"Checked the working tree for other changes"}""", "done")),
            Answer(3, string.Empty, ("c5", "edit", "NOTES.md", NotesEdit, "done")),
            Answer(4, "The twelve notes are sorted newest first, and the summary is at the top of `NOTES.md`. Three notes had no date, so they sit at the end under “Undated” rather than in a guessed position.", ("c6", "shell", "dotnet test", """{"command":"dotnet test"}""", "running")),
        ],
        Changes: [new ConversationChangeBody("NOTES.md", ChangeKinds.Modified, 1, 14, 5), new ConversationChangeBody("notes/2026-11.md", ChangeKinds.Modified, 1, 4, 0)]);

    /// <summary>The board's question (Approval-v11): run the parser's tests, in a session that asks before each change.</summary>
    public static ApprovalRequestedBody Question(SessionId session, DateTimeOffset now) => new(
        ApprovalId.New(Ids),
        Ag1.Domain.Primitives.Sha256Digest.Compute("dotnet test tests/Parser.Tests --filter ErrorCodes"u8),
        "shell",
        Ag1.Domain.Policy.ToolEffect.Execute,
        [new ApprovalFieldBody("Command", "dotnet test tests/Parser.Tests --filter ErrorCodes"), new ApprovalFieldBody("Working folder", @"ag1\src\parser", Detail: true)],
        [Ag1.Domain.Policy.AskReason.ModeRequiresApproval],
        now.AddMinutes(10),
        Tainted: false,
        SessionId: session,
        Tier: Ag1.Domain.Containment.ContainmentTier.Write);

    public ContextViewBody Context() => new(
        Tidy, Sent: true, "auto", Ceiling: 120_000, LowWater: 80_000, "Auto keeps up to 120K in view: this model stays fast and accurate there on this PC.",
        SystemPrompt: 3_100, Tools: 4_700, McpTools: 1_200, Memory: 900, WorkingState: 0, Messages: 22_400, ToolResults: 13_800, InView: 46_100,
        Window: 200_000, Reserved: 32_800, Free: 121_100, Stored: 380_000, Retrievable: 14);

    public static ModelListBody Models() => new(
        [
            new ModelProfileBody("qwen", ModelProtocols.OpenAiCompat, "qwen3.6-35b-a3b", 131_072, 16_384, Local: true, "local", NeedsKey: false, 60_000, 60_000, Served: "Qwen 3.6 35B-A3B"),
            new ModelProfileBody("sonnet", ModelProtocols.Anthropic, "claude-sonnet-5-5", 200_000, 64_000, Local: false, "catalog", NeedsKey: true, 60_000, 60_000, Effort: "high"),
            new ModelProfileBody("opus", ModelProtocols.Anthropic, "claude-opus-5-5", 200_000, 64_000, Local: false, "catalog", NeedsKey: true, 60_000, 60_000),
        ],
        InUse: "qwen",
        Default: "qwen",
        Models:
        [
            new ModelInfoBody("qwen", "qwen3.6-35b-a3b", "Qwen 3.6 35B-A3B", "llama.cpp", new ModelReasoningBody(ProviderWords.ToggleEffort, [new("none", "Off"), new("high", "On")], Controllable: true, "high"), "ready", Shown: true, Available: true, Tested: true, 131_072),
            new ModelInfoBody("sonnet", "claude-sonnet-5-5", "Sonnet 5.5", "anthropic", new ModelReasoningBody("effort", [new("low", "Low"), new("medium", "Medium"), new("high", "High"), new("xhigh", "Extra high"), new("max", "Max")], Controllable: true, "high"), "ready", Shown: true, Available: true, Tested: true, 200_000, Ultra: true),
            new ModelInfoBody("opus", "claude-opus-5-5", "Opus 5.5", "anthropic", new ModelReasoningBody("effort", [new("low", "Low"), new("medium", "Medium"), new("high", "High"), new("xhigh", "Extra high"), new("max", "Max")], Controllable: true, "high"), "ready", Shown: true, Available: true, Tested: true, 200_000, Ultra: true),
        ]);

    internal static ConversationAnswerBody Answer(int request, string text, params (string Id, string Tool, string Summary, string Arguments, string Outcome)[] calls) => new(
        request,
        text,
        TextTruncated: false,
        string.Empty,
        ThinkingTruncated: false,
        [.. calls.Select(static call => call.Tool)],
        calls.Length > 0 ? StopReason.ToolUse : StopReason.EndTurn,
        InputTokens: 4_000,
        OutputTokens: 200,
        ElapsedMs: request switch { 1 => 9_000, 2 => 12_000, 3 => 17_000, _ => 900 },
        [.. calls.Select(static call => new ConversationCallBody(call.Id, call.Tool, call.Summary, call.Arguments, call.Outcome, Level: string.Equals(call.Outcome, CallOutcomes.Running, StringComparison.Ordinal) ? null : CallLevels.Complete))]);
}
