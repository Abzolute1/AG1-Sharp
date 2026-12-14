using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Presentation.TaskPane;
using Ag1.Domain.Primitives;
using Ag1.Testing.Manifest;

namespace Ag1.Desktop.Tests.TaskPane;

/// <summary>
/// The session panel (plan revision 87, design notes C32): its width rules, the width and open state kept
/// with the display preferences and read back exactly, and its overview's lines from what the window holds.
/// </summary>
public sealed class SessionPanelTests
{
    [Fact]
    public void A_drag_is_held_between_the_minimum_and_45_percent_of_the_window_and_closes_below_150_px()
    {
        // v11: 288 px at first, never under 256 px.
        Assert.Equal(288, PanelSizes.Default);
        Assert.Null(PanelSizes.Drag(149, 1_600));
        Assert.Equal(256, PanelSizes.Drag(150, 1_600));
        Assert.Equal(480, PanelSizes.Drag(480, 1_600));
        Assert.Equal(720, PanelSizes.Drag(900, 1_600));
        Assert.Equal(256, PanelSizes.Drag(500, 500));
        Assert.Equal(360, PanelSizes.Shown(500, 800));
        Assert.Equal(256, PanelSizes.Shown(10, 800));
        Assert.False(PanelSizes.IsKeepable(255));
        Assert.False(PanelSizes.IsKeepable(double.NaN));
        Assert.True(PanelSizes.IsKeepable(256));
    }

    [Fact]
    public void The_width_and_open_state_are_kept_and_read_back_and_a_bad_value_gives_the_default()
    {
        string folder = TestManifest.CreateFolder("ag1s-desk-prefs-");
        try
        {
            string file = Path.Combine(folder, "preferences.txt");
            DisplayPreferences fresh = DisplayPreferences.Load(file);
            Assert.Equal((PanelSizes.Default, false, true, ThemeChoice.Graphite), (fresh.PanelWidth, fresh.PanelOpen, fresh.OverviewOpen, fresh.Theme));

            fresh.PanelWidth = 452.5;
            fresh.PanelOpen = true;
            fresh.Theme = ThemeChoice.Tokyo;
            fresh.OverviewOpen = false;
            DisplayPreferences read = DisplayPreferences.Load(file);
            Assert.Equal((452.5, true, false, ThemeChoice.Tokyo), (read.PanelWidth, read.PanelOpen, read.OverviewOpen, read.Theme));

            File.WriteAllText(file, "theme=Light\npanel.width=12\npanel.open=maybe\n");
            DisplayPreferences bad = DisplayPreferences.Load(file);
            Assert.Equal((PanelSizes.Default, false, ThemeChoice.Light), (bad.PanelWidth, bad.PanelOpen, bad.Theme));
        }
        finally
        {
            TestManifest.DeleteFolder(folder);
        }
    }

    [Fact]
    public void The_overview_says_the_state_the_folder_the_model_the_mode_the_trust_and_the_context()
    {
        var overview = new SessionOverview();
        var session = new SessionItem("ses_0000000000000000000000000000abcd", "wsp_0000000000000000000000000000beef", "active", Tainted: true, Mode: null, Run: "needsApproval", WorkspaceName: "notes");
        WorkspaceRow[] workspaces = [new("wsp_0000000000000000000000000000beef", @"C:\work\notes")];
        var model = new ModelCard(new ModelProfileBody("local", ModelProtocols.OpenAiCompat, "qwen", 200_000, 32_768, Local: true, "http://127.0.0.1:8080", NeedsKey: false, 600_000, 60_000), InUse: true);

        overview.Show(session, workspaces, model, "interactive", task: null, lastContext: null);

        Assert.Equal(("attention", "Needs your approval"), (overview.StateKind, overview.StateWords));
        Assert.Equal((@"C:\work\notes", "qwen · on this machine", "Interactive · the policy's"), (overview.Workspace, overview.Model, overview.Mode));
        Assert.Equal(("This session has taken in content from outside its folder.", true), (overview.Trust, overview.Untrusted));
        Assert.Equal(("No goal", false, "No context compiled yet"), (overview.Goal, overview.HasContext, overview.ContextWords));
        Assert.StartsWith("Needs your approval; workspace C:\\work\\notes; model qwen · on this machine; mode Interactive · the policy's; This session has taken in content from outside its folder.", overview.AccessibleName, StringComparison.Ordinal);

        // C33: the context as a whole percentage of the model's window.
        var report = new CompileReport(Sha256Digest.Compute("k"u8), 90_000, 46_000, 124_000, 100_000, 3_000, 4, 0, 0, 78_000, 0, 2, Rebase: false, new RungCounts(1, 0, 0, 0, 0, 0, 0));
        overview.Show(session, workspaces, model, "interactive", task: null, new ContextRow("t / 1", report, Cached: null, Rebase: null));
        Assert.Equal(("23%", true), (overview.ContextPercent, overview.HasContext));

        overview.Show(session with { Tainted = false, Mode = "read-only", Run = "running", WorkspaceId = "wsp_unknown" }, workspaces, inUse: null, string.Empty, task: null, lastContext: null);
        Assert.Equal(("running", "Running", "notes", "No model in use"), (overview.StateKind, overview.StateWords, overview.Workspace, overview.Model));
        Assert.Equal(("Read only", string.Empty, false), (overview.Mode, overview.Trust, overview.Untrusted));

        overview.Show(session: null, workspaces, model, "interactive", task: null, lastContext: null);
        Assert.Equal((string.Empty, string.Empty, false), (overview.StateWords, overview.AccessibleName, overview.HasContext));
    }
}
