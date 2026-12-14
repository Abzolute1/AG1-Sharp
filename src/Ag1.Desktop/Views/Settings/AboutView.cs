using Ag1.Contracts.Ipc;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// About: the version with its commit, the build, where data lives and the background service, as key-value rows with no rules; the
/// logs folder (the Host's, from <c>host.logs</c>, else the desktop's own) and the licences of what AG1 Sharp ships.
/// </summary>
internal sealed class AboutView : UserControl, ISettingsTopicView
{
    private readonly SettingsWindowFacts? _facts;
    private readonly StackPanel _rows = new();
    private readonly TextBlock _note = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap };
    private ShellContext? _context;

    public AboutView(SettingsWindowFacts? facts)
    {
        _facts = facts;
        var page = new StackPanel();
        page.Children.Add(SettingsParts.Lead("AG1 Sharp, a local agent for Windows that asks before it acts."));
        page.Children.Add(SettingsParts.Heading("This copy", first: true));
        page.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsList"), Child = _rows });
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 16, 0, 0) };
        var logs = new Button { Content = "Open logs folder", Style = SettingsParts.Style("Ag1SettingsButton") };
        AutomationProperties.SetAutomationId(logs, "settings.about.logs");
        AutomationProperties.SetName(logs, "Open the folder of AG1 Sharp's logs");
        logs.Click += (_, _) => Faults.Run(OpenLogsAsync);
        var licences = new Button { Content = "Licences", Style = SettingsParts.Style("Ag1SettingsQuiet") };
        AutomationProperties.SetAutomationId(licences, "settings.about.licences");
        AutomationProperties.SetName(licences, "Open the licences of what AG1 Sharp ships");
        licences.Click += (_, _) => Faults.Run(() => SessionActions.OpenFolderAsync(Path.Combine(AppContext.BaseDirectory, "Licences")));
        actions.Children.Add(logs);
        actions.Children.Add(licences);
        page.Children.Add(actions);
        _note.Margin = new Thickness(0, 8, 0, 0);
        AutomationProperties.SetLiveSetting(_note, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        page.Children.Add(_note);
        Content = page;
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => false;

    public void Attach(ShellContext context) => _context = context;

    public Task ShowAsync(string page)
    {
        _rows.Children.Clear();
        _rows.Children.Add(SettingsParts.Fact("Version", BuildVersion.Describe(typeof(AboutView).Assembly), "settings.about.version"));
        _rows.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        _rows.Children.Add(SettingsParts.Fact("Build", _facts?.BuildId ?? string.Empty, "settings.about.build", code: true));
        _rows.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        _rows.Children.Add(SettingsParts.Fact("Data", SingleInstance.DataDirectory(), "settings.about.data", code: true));
        _rows.Children.Add(new Border { Style = SettingsParts.Style("Ag1SettingsRule") });
        string host = _context?.Shell.Status is { } status ? (status.Offline ? "Running, offline" : "Running") + (string.Equals(status.Role, IpcProtocol.OwnerRole, StringComparison.Ordinal) ? ", this window is the owner's" : string.Empty) : "Not connected";
        _rows.Children.Add(SettingsParts.Fact("Background service", host, "settings.about.host"));
        return Task.CompletedTask;
    }

    public void Left() => _note.Text = string.Empty;

    /// <summary>Opens the Host's log folder when it says where, else the desktop's own log's folder.</summary>
    private async Task OpenLogsAsync()
    {
        string? folder = null;
        if (_context?.Shell.Settings?.Calls is { } calls)
        {
            try
            {
                HostLogsBody logs = await calls.CallAsync<EmptyBody, HostLogsBody>(UiMethods.HostLogs, new EmptyBody(), CancellationToken.None).ConfigureAwait(true);
                folder = logs.Folder;
            }
            catch (HostCallException)
            {
                // An older service: the desktop's own log below.
            }
        }

        folder ??= Faults.Log is { } log ? Path.GetDirectoryName(log) : null;
        if (folder is null || !Directory.Exists(folder))
        {
            _note.Text = "No log has been written yet.";
            return;
        }

        await SessionActions.OpenFolderAsync(folder).ConfigureAwait(true);
    }
}
