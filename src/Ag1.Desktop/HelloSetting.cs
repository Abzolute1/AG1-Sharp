using System.ComponentModel;
using Ag1.Desktop.Presentation.Approvals;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The Settings page's Windows Hello switch (plan revision 92, design notes C36). It shows what the Host
/// last said; a flip only sends <c>policy.set{helloRequired}</c>, which the Host asks in the approval dialog, and the switch
/// then shows what the Host answered, whatever was pressed. Whether Windows Hello can be asked is read each time Settings
/// opens. The approval dialog asks the same verifier, which the window gives it at launch.
/// </summary>
internal sealed class HelloSetting
{
    private readonly ShellViewModel _shell;
    private readonly ToggleSwitch _switch;
    private readonly IHelloVerifier _verifier;
    private ModeViewModel? _mode;
    private bool _showing;

    public HelloSetting(ShellViewModel shell, ToggleSwitch toggle, IHelloVerifier verifier, Navigation navigation)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(toggle);
        ArgumentNullException.ThrowIfNull(navigation);
        _shell = shell;
        _switch = toggle;
        _verifier = verifier;
        shell.PropertyChanged += (_, _) => Rewire();
        toggle.Toggled += (_, _) => Faults.Run(FlipAsync);
        navigation.PropertyChanged += (_, args) =>
        {
            if (string.Equals(args.PropertyName, nameof(Navigation.Page), StringComparison.Ordinal) && string.Equals(navigation.Page, "settings", StringComparison.Ordinal))
            {
                Faults.Run(CheckAsync);
            }
        };
        Rewire();

        // The page is made as it is first shown: that showing is checked now.
        if (string.Equals(navigation.Page, "settings", StringComparison.Ordinal))
        {
            Faults.Run(CheckAsync);
        }
    }

    private void Rewire()
    {
        if (ReferenceEquals(_mode, _shell.ModePage) || _shell.ModePage is not { } mode)
        {
            return;
        }

        if (_mode is { } old)
        {
            old.PropertyChanged -= OnModeChanged;
        }

        _mode = mode;
        mode.PropertyChanged += OnModeChanged;
        Show();
    }

    private void OnModeChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (string.Equals(args.PropertyName, nameof(ModeViewModel.HelloRequired), StringComparison.Ordinal))
        {
            Show();
        }
    }

    private async Task CheckAsync()
    {
        if (_mode is { } mode)
        {
            mode.HelloAvailable = await _verifier.IsAvailableAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    private async Task FlipAsync()
    {
        if (_showing || _mode is not { } mode || _switch.IsOn == mode.HelloRequired)
        {
            return;
        }

        await mode.SetHelloAsync(_switch.IsOn, CancellationToken.None).ConfigureAwait(true);
        Show();
    }

    /// <summary>Puts the switch where the Host's policy is, without sending anything.</summary>
    private void Show()
    {
        if (_mode is { } mode && _switch.IsOn != mode.HelloRequired)
        {
            _showing = true;
            _switch.IsOn = mode.HelloRequired;
            _showing = false;
        }
    }
}
