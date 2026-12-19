using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// General: notifications, this PC's own and saved at once; Windows Hello before approvals, the Host's to change, confirmed in the
/// approval sheet and shown as the Host answered; and what <see cref="GeneralParts"/> adds.
/// </summary>
internal sealed partial class GeneralView : UserControl, ISettingsTopicView
{
    private readonly SettingsWindowFacts? _facts;
    private ShellContext? _context;
    private ModeViewModel? _mode;

    public GeneralView(SettingsWindowFacts? facts)
    {
        _facts = facts;
        InitializeComponent();
    }

    public FrameworkElement View => this;

    public UIElement? TitleActions => null;

    public bool NeedsHost => false;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        NotificationsSwitch.IsOn = context.Preferences.Notifications;
        NotificationsSwitch.IsEnabled = _facts?.NotificationsAvailable ?? false;
        if (_facts is { NotificationsAvailable: false })
        {
            NotificationsLine.Text = "Windows does not let this copy of AG1 Sharp show notifications";
        }

        NotificationsSwitch.Toggled += (_, _) => context.Preferences.Notifications = NotificationsSwitch.IsOn;
        if (_facts is { } facts)
        {
            _ = new HelloSetting(context.Shell, HelloSwitch, facts.Hello, context.Nav);
        }

        if (context.Shell.ModePage is null)
        {
            GeneralParts.Fill(More, context);
            Access.Content = GeneralParts.Level(context);
        }

        context.Shell.PropertyChanged += (_, _) => Follow();
        Follow();
    }

    public Task ShowAsync(string page) => _context?.Shell.ModePage?.LoadAsync(CancellationToken.None) ?? Task.CompletedTask;

    public void Left()
    {
    }

    private void Follow()
    {
        if (ReferenceEquals(_mode, _context?.Shell.ModePage))
        {
            return;
        }

        if (_mode is { } old)
        {
            old.PropertyChanged -= OnModeChanged;
        }

        _mode = _context?.Shell.ModePage;
        if (_mode is { } mode)
        {
            mode.PropertyChanged += OnModeChanged;
        }

        if (_context is { } context)
        {
            GeneralParts.Fill(More, context);
            Access.Content = GeneralParts.Level(context);
        }

        OnModeChanged(null, new PropertyChangedEventArgs(string.Empty));
    }

    private void OnModeChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        HelloLine.Text = _mode?.HelloWords ?? "Shown once AG1 Sharp's background service answers";
        HelloSwitch.IsEnabled = _mode?.CanChangeHello ?? false;
    });
}
