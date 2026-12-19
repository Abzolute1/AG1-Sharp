using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of Settings → Memories for the owner's review (owner memory of 2026-12-12), against a scripted Host: in the dark and the light
/// theme, at 100% and 150%, with a few entries about the owner (one by the owner, one a model saved with approval, one archived) and one
/// folder's, and with nothing kept. On the way it checks what a picture cannot: the page is "Memories", apart from "Working memory", and
/// each row's buttons are reachable by automation id. Written to the folder <c>AG1_MEMORY_OUT</c> names, and skipped without it.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class MemoriesScreenshotTests
{
    private const string OutVariable = "AG1_MEMORY_OUT";

    private static readonly WorkspaceId Folder = WorkspaceId.Parse("wsp_000000000000000000000000000000c1");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static MemoryEntryBody Entry(string id, string text, bool active, string by, string when) => new(id, text, "style", false, active, when, by);

    private static MemoryListBody Mine(bool empty) => empty
        ? new MemoryListBody(0, 0, MemoryMethods.MostActive, [])
        : new MemoryListBody(
            5,
            2,
            MemoryMethods.MostActive,
            [
                Entry("mem_000000000000000000000000000000a1", "Answer briefly, in British English. Say so plainly when you are not sure.", true, "owner", "2026-12-12T09:14:00Z"),
                Entry("mem_000000000000000000000000000000a2", "Never push to a remote unless I ask for it in that message.", true, "model", "2026-12-11T17:40:00Z"),
                Entry("mem_000000000000000000000000000000a3", "Use tabs in C# files.", false, "owner", "2026-12-02T08:05:00Z"),
            ]);

    /// <summary>A few entries, one of them turned off; the same with the switch "Memories about you" off; nothing kept.</summary>
    private const string Entries = "entries", SwitchedOff = "switched-off", Empty = "empty";

    public static TheoryData<string, int, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, int, string>();
            foreach (string state in new[] { Entries, SwitchedOff, Empty })
            {
                foreach (string theme in new[] { nameof(ThemeChoice.Graphite), nameof(ThemeChoice.Light) })
                {
                    cases.Add(theme, 100, state);
                    cases.Add(theme, 150, state);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Memories_drawn_for_the_owners_review(string theme, int scale, string state)
    {
        bool empty = string.Equals(state, Empty, StringComparison.Ordinal);
        bool off = string.Equals(state, SwitchedOff, StringComparison.Ordinal);
        string? output = Environment.GetEnvironmentVariable(OutVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(output), $"Set {OutVariable} to the folder the pictures go to.");
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        // The window connects only once the Host has said who it is and what it holds (host.status and the rest of the board's scene);
        // until then Settings has no page model, and a Host-backed page draws nothing.
        var scene = new BoardScene(TimeProvider.System.GetUtcNow());
        await using ScriptedHost host = ScriptedHost.Start(scripted =>
        {
            scene.Serve(scripted);
            scripted.Answer<MemoryScopeBody, MemoryListBody>(MemoryMethods.List, scope => scope.WorkspaceId is null
                    ? Mine(empty)
                    : scope.WorkspaceId == Folder
                        ? new MemoryListBody(2, 1, MemoryMethods.MostActive, [Entry("mem_000000000000000000000000000000b1", "Tests run with dotnet build, then the test programs under tests\\*\\bin.", true, "model", "2026-12-10T12:00:00Z")], scope.WorkspaceId)
                        : new MemoryListBody(0, 0, MemoryMethods.MostActive, [], scope.WorkspaceId))
                .Answer(UiMethods.WorkspaceList, new WorkspaceListBody(empty ? [scene.Notes, scene.Code, scene.Site] : [scene.Notes, scene.Code, scene.Site, new WorkspaceInfoBody(Folder, "D:\\code\\app")]))
                .Answer<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, read => read.SessionId is { } session
                    ? new SessionSettingsBody(4, 4, session, Running: 1)
                    : new SessionSettingsBody(4, 4, OwnerMemory: off ? false : null));
        });
        string file = DisplayPreferences.FileIn(host.DataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, $"window=20,20,1800,1125,False\ntheme={theme}\nui.scale={scale}\n", Ct);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.DataDirectory, Ct);

        (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
        Element page = await app.ElementAsync("settings.topic.memories", Ct);
        Assert.Equal("Memories", page.Name);
        Assert.NotNull(Element.Find(app.Uia, app.Window, "settings.topic.memory"));
        page.Invoke();
        await app.ElementAsync("memories.add.text", Ct);
        if (empty)
        {
            await app.ElementAsync("memories.empty", Ct);
        }
        else
        {
            await app.ElementAsync("memories.row.mem_000000000000000000000000000000a1.edit", Ct);
            Assert.NotNull(Element.Find(app.Uia, app.Window, "memories.row.mem_000000000000000000000000000000a1.off"));
            await SettingsScroll.RevealAsync(app, "memories.row.mem_000000000000000000000000000000a3.on", Ct);
            await PolishCapture.ScrollAsync(app, 0);
        }

        // What is below the window's fold (the folders, at 150%) is not in the automation tree until scrolled to; the picture shows the top.
        Assert.NotNull(Element.Find(app.Uia, app.Window, "memories.switch"));
        if (scale == 100)
        {
            Assert.NotNull(Element.Find(app.Uia, app.Window, "memories.folders.switch"));
            Assert.True(empty || Element.Find(app.Uia, app.Window, "memories.row.mem_000000000000000000000000000000b1.delete") is not null, "The folder's entry has no Delete.");
        }
        string given = (await app.ElementAsync("memories.given", Ct)).Name;
        Assert.StartsWith(off ? "Memories about you are off" : "Every entry here that is on is given", given, StringComparison.Ordinal);

        WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
        Directory.CreateDirectory(output!);
        capture.Save(Path.Combine(output!, $"memories-{state}-{tone}-{scale}.png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
