using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The composer's folder chooser against a real Host in its own data folder (plan revision 150): a granted folder picked from the list,
/// or by its path, binds the chat through New session's own call: a blank session in that folder, opened again rather than made twice,
/// with the words typed carried over. The folder is one the bench makes; nothing of the owner's is read or granted.
/// </summary>
public sealed class FolderChooserHostTests
{
    private static readonly BroadPlaces Nowhere = new([@"Q:\Users\me"], [@"Q:\Windows"], [@"Q:\data"], [@"Q:\Users\me\Documents"]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Against_the_Host_picking_a_granted_folder_opens_a_blank_session_bound_to_it_and_carries_the_words()
    {
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        string root = bench.NewDirectory("chooser-game");
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        var ui = new InlineUi();
        await using var shell = new ShellViewModel(new BenchConnector(bench.Options.PipeName), ui, "test-desktop");
        await shell.ConnectAsync(startHost: false, Ct);
        var model = new FolderChooserModel(new ShellFolderCalls(() => shell.Settings, shell.NewSessionAsync), Nowhere, ui, TimeProvider.System);

        IReadOnlyList<WorkspaceChoice> choices = await model.ChoicesAsync(ui.Read(() => shell.Sessions.ToArray()), Ct);
        WorkspaceChoice game = Assert.Single(choices, choice => choice.Is(workspace.RootPath));
        string? carried = await model.ChooseAsync(game, () => "build a 2d platformer here", Ct);

        Assert.Equal("build a 2d platformer here", carried);
        SessionItem opened = Assert.IsType<SessionItem>(shell.SelectedSession);
        Assert.Equal((TypedId.Format(workspace.WorkspaceId), true), (opened.WorkspaceId, opened.IsBlank));
        Assert.NotNull(shell.Conversation);

        // Picked again by its path, in another case: the same blank session, not a second one.
        Assert.Equal("again", await model.ChoosePathAsync(root.ToUpperInvariant() + @"\", () => "again", Ct));
        Assert.Equal(opened.SessionId, shell.SelectedSession?.SessionId);
        Assert.Single(ui.Read(() => shell.Sessions.Where(session => string.Equals(session.WorkspaceId, opened.WorkspaceId, StringComparison.Ordinal)).ToArray()));
    }
}
