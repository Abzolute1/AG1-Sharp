using System.ComponentModel;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// What General holds beside notifications and Windows Hello (2026-12-03), each what the product does today: starting with Windows; the
/// folder new sessions start in and the access level the model works at, with the way to Access; the language of dates and numbers;
/// and this copy's version, with the way to About. No control here does nothing.
/// </summary>
internal static class GeneralParts
{
    /// <summary>Fills <paramref name="more"/> for <paramref name="context"/>.</summary>
    public static void Fill(StackPanel more, ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(more);
        ArgumentNullException.ThrowIfNull(context);
        more.Children.Clear();
        var startNote = new TextBlock { Text = "Opens AG1 Sharp when you sign in to Windows." };
        ToggleSwitch start = SettingsControls.Switch(StartWithWindows.IsOn(), "settings.start-with-windows", "Start AG1 Sharp when you sign in to Windows", on =>
        {
            if (!StartWithWindows.Set(on))
            {
                startNote.Text = "Windows did not allow this change. Nothing was changed.";
            }
        });
        more.Children.Add(SettingsParts.Group("Windows", SettingsParts.Setting("Start with Windows", startNote, start)));

        more.Children.Add(SettingsParts.Group(
            "New sessions",
            SettingsParts.Setting("Folder for new sessions", "Where a new session starts. A chat with no folder keeps its files in AG1 Sharp's own folder.", Folder(context)),
            Level(context)));

        int at = Math.Max(0, Cultures.All.ToList().FindIndex(choice => string.Equals(choice.Name, context.Preferences.Culture, StringComparison.Ordinal)));
        Button language = SettingsControls.Dropdown([.. Cultures.All.Select(static choice => choice.Label)], at, index => context.Preferences.Culture = Cultures.All[index].Name, SettingsParts.ChoiceWidth, "settings.culture", "Language of dates and numbers");
        var sample = new TextBlock();
        SettingsParts.Dotted(sample, [Cultures.Sample(System.Globalization.CultureInfo.CurrentCulture, TimeProvider.System.GetLocalNow()), "applies the next time AG1 Sharp starts"]);
        more.Children.Add(SettingsParts.Group("Language", SettingsParts.Setting("Dates and numbers", sample, language)));

        var about = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "About" };
        AutomationProperties.SetAutomationId(about, "settings.version.about");
        AutomationProperties.SetName(about, "Open About: the build, where data lives and the licences");
        about.Click += (_, _) => context.Nav.Show("about");
        more.Children.Add(SettingsParts.Group("This copy", SettingsParts.Setting("Version", Ag1.Contracts.Ipc.BuildVersion.Describe(typeof(GeneralParts).Assembly), about)));
    }

    /// <summary>The folder a new session starts in: a chat with no folder, or one of the folders granted, read from the Host.</summary>
    private static ContentPresenter Folder(ShellContext context)
    {
        var host = new ContentPresenter();
        void Show()
        {
            WorkspaceRow[] folders = [.. context.Shell.WorkspacesPage?.Workspaces ?? []];
            string[] choices = ["A chat with no folder", .. folders.Select(static folder => folder.Name)];
            int at = Array.FindIndex(folders, folder => string.Equals(folder.WorkspaceId, context.Preferences.NewSessionFolder, StringComparison.Ordinal)) + 1;
            host.Content = SettingsControls.Dropdown(choices, at, index => context.Preferences.NewSessionFolder = index == 0 ? string.Empty : folders[index - 1].WorkspaceId, SettingsParts.ChoiceWidth, "settings.new-session-folder", "Folder for new sessions");
        }

        if (context.Shell.WorkspacesPage is { } page)
        {
            page.Workspaces.CollectionChanged += (_, _) => host.DispatcherQueue?.TryEnqueue(Show);
            if (page.Workspaces.Count == 0)
            {
                Faults.Run(() => page.LoadAsync(CancellationToken.None));
            }
        }

        Show();
        return host;
    }

    /// <summary>The level the model works at, in words, and the way to Access, where it is changed and confirmed.</summary>
    private static Grid Level(ShellContext context)
    {
        var line = new TextBlock();
        var change = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Change in Access" };
        AutomationProperties.SetAutomationId(change, "settings.access-level");
        AutomationProperties.SetName(change, "Change the access level in Access");
        change.Click += (_, _) => context.Nav.Show("access");
        void Show() => line.Text = context.Shell.ModePage is { Mode.Length: > 0 } mode ? "Now: " + mode.ModeWords : "Shown once AG1 Sharp's background service answers.";
        if (context.Shell.ModePage is INotifyPropertyChanged mode)
        {
            mode.PropertyChanged += (_, _) => line.DispatcherQueue?.TryEnqueue(Show);
        }

        Show();
        return SettingsParts.Setting("Access level", line, change);
    }
}
