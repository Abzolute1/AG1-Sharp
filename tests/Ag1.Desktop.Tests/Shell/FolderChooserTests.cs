using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The composer's folder chooser (plan revision 150; the owner's "inside C:\Users\…\2d-test" of 2026-12-04): what it lists and in which
/// order, its search, the hint a first message's folder gives, and a choice that opens a blank session through New session's own call,
/// granting first through the Workspaces page's own grant, with the words typed carried over. The Host is scripted here; the paths are
/// names only, never read, except where a test says it reads its own temporary folder.
/// </summary>
public sealed class FolderChooserTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
    private static readonly BroadPlaces Nowhere = new([@"Q:\Users\me"], [@"Q:\Windows"], [@"Q:\data"], [@"Q:\Users\me\Documents"]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_chooser_lists_the_most_recently_used_first_then_by_name_with_the_chats_once()
    {
        (string, string)[] granted = [("wsp_a", @"C:\code\alpha"), ("wsp_b", @"C:\code\beta"), ("wsp_c", @"D:\games\2d-test"), ("wsp_chats", WorkspaceChoices.ChatsFolder)];
        SessionItem[] sessions =
        [
            Session("ses_1", "wsp_b", minutes: 5),
            Session("ses_2", "wsp_c", minutes: 30),
            Session("ses_3", "wsp_b", minutes: 50),
            Session("ses_4", "wsp_chats", minutes: 40, path: WorkspaceChoices.ChatsFolder),
        ];

        IReadOnlyList<WorkspaceChoice> choices = WorkspaceChoices.Of(granted, sessions);

        Assert.Equal(["beta", "Chats", "2d-test", "alpha"], choices.Select(static choice => choice.Name), StringComparer.Ordinal);
        Assert.Equal([false, true, false, false], choices.Select(static choice => choice.IsChat));
        Assert.Null(choices[1].WorkspaceId);
        Assert.Equal("composer.folder.choice.chats", choices[1].AutomationId);

        // With nothing granted yet the chats are still there, to go back to a chat with no folder.
        Assert.Equal(WorkspaceChoices.ChatsName, Assert.Single(WorkspaceChoices.Of([], [])).Name);
        Assert.Same(choices[2], WorkspaceChoices.Current(choices, @"d:\GAMES\2d-test\"));
        Assert.Null(WorkspaceChoices.Current(choices, string.Empty));
    }

    [Fact]
    public void The_search_keeps_the_folders_whose_name_or_path_holds_every_word_typed_in_their_order()
    {
        IReadOnlyList<WorkspaceChoice> choices = WorkspaceChoices.Of([("wsp_a", @"C:\code\alpha"), ("wsp_b", @"C:\code\beta"), ("wsp_c", @"D:\games\2d-test")], [Session("ses_1", "wsp_c", minutes: 1)]);

        Assert.Equal(4, WorkspaceChoices.Filter(choices, "   ").Count);
        Assert.Equal(["2d-test"], WorkspaceChoices.Filter(choices, "2D").Select(static choice => choice.Name), StringComparer.Ordinal);
        Assert.Equal(["alpha", "beta"], WorkspaceChoices.Filter(choices, @"c:\code").Select(static choice => choice.Name), StringComparer.Ordinal);
        Assert.Equal(["beta"], WorkspaceChoices.Filter(choices, "code BET").Select(static choice => choice.Name), StringComparer.Ordinal);
        Assert.Equal(["Chats"], WorkspaceChoices.Filter(choices, "chats").Select(static choice => choice.Name), StringComparer.Ordinal);
        Assert.Empty(WorkspaceChoices.Filter(choices, "gamma"));
    }

    [Fact]
    public void A_folder_the_message_names_is_found_quoted_or_bare_with_spaces_and_not_inside_the_chats_folder()
    {
        HashSet<string> folders = new([@"P:\Users\you\Documents\2d-test", @"C:\My Projects\space game", @"C:\work", @"C:\work\site", @"E:\shared"], StringComparer.OrdinalIgnoreCase);
        bool Exists(string path) => folders.Contains(path);

        Assert.Equal(@"P:\Users\you\Documents\2d-test", FolderHints.Find(@"inside P:\Users\you\Documents\2d-test make a platformer.", @"P:\Users\you\AG1 Sharp", Exists, Nowhere));
        Assert.Equal(@"C:\My Projects\space game", FolderHints.Find(@"Work in ""C:\My Projects\space game"" please", string.Empty, Exists, Nowhere));
        Assert.Equal(@"C:\My Projects\space game", FolderHints.Find(@"open C:\My Projects\space game and add a menu", string.Empty, Exists, Nowhere));
        Assert.Equal(@"C:\My Projects\space game", FolderHints.Find("look at `C:/My Projects/space game/`", string.Empty, Exists, Nowhere));

        // Inside the chat's folder, or that folder itself: no hint; the next folder named is offered instead.
        Assert.Null(FolderHints.Find(@"tidy C:\work\site", @"C:\work", Exists, Nowhere));
        Assert.Null(FolderHints.Find(@"tidy C:\WORK\", @"C:\work", Exists, Nowhere));
        Assert.Equal(@"E:\shared", FolderHints.Find(@"copy C:\work\site to E:\shared", @"C:\work", Exists, Nowhere));

        // A folder that is not there, a network path, a refused folder and words with no path give none.
        Assert.Null(FolderHints.Find(@"inside C:\nowhere\at all", string.Empty, Exists, Nowhere));
        Assert.Null(FolderHints.Find(@"inside \\server\share\game", string.Empty, Exists, Nowhere));
        Assert.Null(FolderHints.Find("make a 2d platformer", string.Empty, Exists, Nowhere));
        folders.Add(@"Q:\Windows\System32");
        Assert.Null(FolderHints.Find(@"inside Q:\Windows\System32", string.Empty, Exists, Nowhere));

        Assert.Equal([@"C:\a b to|C:\a b|C:\a", @"D:\c"], FolderHints.Mentions(@"from C:\a b to ""D:\c""").Select(static readings => string.Join('|', readings)), StringComparer.Ordinal);
    }

    [Fact]
    public void Only_a_folder_on_this_pc_counts_never_a_file_a_missing_folder_or_a_network_path()
    {
        string folder = Directory.CreateTempSubdirectory("ag1s-hint-").FullName;
        try
        {
            string file = Path.Combine(folder, "notes.txt");
            File.WriteAllText(file, "x");

            Assert.True(FolderHints.IsLocalFolder(folder));
            Assert.False(FolderHints.IsLocalFolder(file));
            Assert.False(FolderHints.IsLocalFolder(Path.Combine(folder, "missing")));
            Assert.False(FolderHints.IsLocalFolder(@"\\localhost\c$"));
            Assert.False(FolderHints.IsLocalFolder("relative"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Choosing_a_granted_folder_opens_its_blank_session_through_new_sessions_call_and_carries_the_words()
    {
        var calls = new Calls([("wsp_a", @"C:\code\alpha")]);
        var ui = new InlineUi();
        var model = new FolderChooserModel(calls, Nowhere, ui, TimeProvider.System, static _ => false);
        string typed = "make a 2d platformer";

        string? carried = await model.ChooseAsync(new WorkspaceChoice("wsp_a", @"C:\code\alpha", "alpha", null), () => typed, Ct);
        Assert.Equal("make a 2d platformer", carried);
        Assert.Equal(["wsp_a"], calls.Opened);
        Assert.Empty(calls.Granted);

        // The chats go through New session's own call with no folder.
        _ = await model.ChooseAsync(new WorkspaceChoice(null, WorkspaceChoices.ChatsFolder, "Chats", null), () => typed, Ct);
        Assert.Equal(["wsp_a", null], calls.Opened);

        // A folder picked by its path: the granted one is opened as it is, one inside it opens it and says so.
        _ = await model.ChoosePathAsync(@"c:\CODE\alpha\", () => typed, Ct);
        _ = await model.ChoosePathAsync(@"C:\code\alpha\site", () => typed, Ct);
        Assert.Equal(["wsp_a", null, "wsp_a", "wsp_a"], calls.Opened);
        Assert.Equal(@"C:\code\alpha\site is inside C:\code\alpha, which is already a workspace, so the chat works there.", model.Note);
        Assert.Empty(calls.Granted);
    }

    [Fact]
    public async Task A_folder_not_granted_yet_is_granted_through_the_workspaces_page_then_opened_and_a_refusal_opens_nothing()
    {
        var host = new SampleSettingsCalls();
        FolderSamples.Install(host);
        var ui = new InlineUi();
        var settings = new SettingsHost(host, ui);
        var opened = new List<string?>();
        var calls = new ShellFolderCalls(() => settings, (id, _) =>
        {
            opened.Add(id);
            return Task.CompletedTask;
        });
        var model = new FolderChooserModel(calls, Nowhere, ui, TimeProvider.System, static _ => false);

        string? carried = await model.ChoosePathAsync(@"P:\Users\you\Documents\2d-test", () => "build it here", Ct);

        Assert.Equal("build it here", carried);
        Assert.Contains((UiMethods.WorkspaceGrant, (object)new WorkspaceGrantBody(@"P:\Users\you\Documents\2d-test")), host.Sent);
        string granted = Assert.Single(opened)!;
        Assert.Contains(settings.Page(static (c, u) => new FoldersViewModel(c, u)).Workspaces, row => string.Equals(row.WorkspaceId, granted, StringComparison.Ordinal) && string.Equals(row.Name, "2d-test", StringComparison.Ordinal));
        Assert.Equal((string.Empty, false), (model.Note, model.IsBusy));

        // The Host's refusal is said in its words, and no session is opened; a refused place never reaches the Host.
        _ = host.Refuse(UiMethods.WorkspaceGrant, "The folder holds more files than a grant may cover");
        Assert.Null(await model.ChoosePathAsync(@"P:\big", () => "x", Ct));
        Assert.Equal(("The folder holds more files than a grant may cover.", 1), (model.Note, opened.Count));
        int sent = host.Sent.Count;
        Assert.Null(await model.ChoosePathAsync(@"Q:\Windows\Temp", () => "x", Ct));
        Assert.Equal(sent, host.Sent.Count);
        Assert.StartsWith(@"Q:\Windows\Temp belongs to Windows", model.Note, StringComparison.Ordinal);

        // A window that is not the owner's grants nothing.
        var other = new SampleSettingsCalls(owner: false);
        FolderSamples.Install(other);
        var watcher = new FolderChooserModel(new ShellFolderCalls(() => new SettingsHost(other, ui), (_, _) => Task.CompletedTask), Nowhere, ui, TimeProvider.System);
        Assert.Null(await watcher.ChoosePathAsync(@"P:\elsewhere", () => "x", Ct));
        Assert.Equal("Only the owner's window can grant or revoke a folder. This window shows them.", watcher.Note);
    }

    [Fact]
    public async Task A_large_folder_is_asked_about_once_more_and_the_offer_switches_only_on_its_action()
    {
        var calls = new Calls([("wsp_d", @"Q:\Users\me\Documents")]);
        var model = new FolderChooserModel(calls, Nowhere, new InlineUi(), TimeProvider.System, static path => path is @"P:\Users\you\Documents\2d-test" or @"Q:\Users\me\Documents");

        Assert.Null(await model.ChoosePathAsync(@"Q:\Users\me\Documents", () => "x", Ct));
        Assert.Equal(("Everything in Q:\\Users\\me\\Documents would be open to the model, to read and to change; work there anyway?", "Work there"), (model.Note, model.Action));
        Assert.Empty(calls.Opened);
        Assert.Equal("x", await model.ActAsync(() => "x", Ct));
        Assert.Equal(["wsp_d"], calls.Opened);

        // The offer: shown, never acted on by itself, and acted on by its action (the grant asks the owner).
        Assert.Equal(@"P:\Users\you\Documents\2d-test", await model.OfferAsync(@"inside P:\Users\you\Documents\2d-test make a game", string.Empty, Ct));
        Assert.Equal(("Work in P:\\Users\\you\\Documents\\2d-test instead?", "Work there"), (model.Note, model.Action));
        Assert.Single(calls.Opened);
        Assert.Equal("inside it", await model.ActAsync(() => "inside it", Ct));
        Assert.Equal([@"P:\Users\you\Documents\2d-test"], calls.Granted);
        Assert.Equal(["wsp_d", "wsp_new"], calls.Opened);

        // A message that names no folder any more takes the offer away.
        _ = await model.OfferAsync(@"inside P:\Users\you\Documents\2d-test", string.Empty, Ct);
        Assert.Null(await model.OfferAsync("make a game", string.Empty, Ct));
        Assert.Equal((string.Empty, string.Empty), (model.Note, model.Action));
    }

    private static SessionItem Session(string id, string workspace, int minutes, string path = "") =>
        new(id, workspace, "active", false, null, "idle", "x", Heading: "A title", LastActivityUtc: Noon.AddMinutes(minutes), WorkspacePath: path);

    /// <summary>A scripted Host for the chooser: what is granted, each grant asked for and each session opened.</summary>
    private sealed class Calls(IReadOnlyList<(string WorkspaceId, string RootPath)> granted) : IFolderCalls
    {
        private readonly List<(string WorkspaceId, string RootPath)> _granted = [.. granted];

        public List<string?> Opened { get; } = [];

        public List<string> Granted { get; } = [];

        public Task<IReadOnlyList<(string WorkspaceId, string RootPath)>> GrantedAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<(string, string)>>([.. _granted]);

        public Task<(string? WorkspaceId, string Problem)> GrantAsync(string path, CancellationToken cancellationToken)
        {
            Granted.Add(path);
            _granted.Add(("wsp_new", path));
            return Task.FromResult<(string?, string)>(("wsp_new", string.Empty));
        }

        public Task OpenAsync(string? workspaceId, CancellationToken cancellationToken)
        {
            Opened.Add(workspaceId);
            return Task.CompletedTask;
        }
    }
}
