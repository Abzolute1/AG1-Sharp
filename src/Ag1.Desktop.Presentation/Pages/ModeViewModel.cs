using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The policy's mode on the Settings page (P6.4 contract 3; plan revision 85, design notes C30), as
/// <c>policy.get</c> gives it. A change only sends <c>policy.set{mode}</c>: the Host asks in the approval dialog and decides, and the
/// mode shown is the one the Host answers with. Windows Hello (C36) is the policy's too: <c>policy.set{helloRequired}</c>, asked
/// the same way.
/// </summary>
public sealed partial class ModeViewModel : ObservableObject
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;

    public ModeViewModel(HostConnection connection, IUiDispatcher ui)
    {
        _connection = connection;
        _ui = ui;
    }

    /// <summary>The mode in force, as the wire spells it: <c>interactive</c>, <c>autonomous</c> or <c>read-only</c>; empty until read.</summary>
    [ObservableProperty]
    public partial string Mode { get; private set; } = string.Empty;

    /// <summary>What became of the last change, or why none can be sent; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = string.Empty;

    /// <summary>Whether a change is on its way.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>Whether the mode can be changed here: an owner connection, nothing on its way.</summary>
    public bool CanChange => _connection.IsOwner && !IsBusy;

    /// <summary>Whether the policy requires Windows Hello, as the Host last said.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeHello))]
    [NotifyPropertyChangedFor(nameof(HelloWords))]
    public partial bool HelloRequired { get; private set; }

    /// <summary>Whether Windows Hello can be asked on this PC, as the window found when Settings opened.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChangeHello))]
    [NotifyPropertyChangedFor(nameof(HelloWords))]
    public partial bool HelloAvailable { get; set; }

    /// <summary>Whether the Windows Hello setting can be changed: as the mode, and turned on only where Windows Hello can be asked.</summary>
    public bool CanChangeHello => CanChange && (HelloAvailable || HelloRequired);

    /// <summary>What the Windows Hello setting does, and why it cannot be turned on when it cannot.</summary>
    public string HelloWords => !HelloAvailable && !HelloRequired
        ? "Windows Hello is not set up on this PC, so it cannot be turned on. Set it up in Windows Settings, Accounts, Sign-in options."
        : "When on, approving an action outside containment or a change of the background service's settings also asks for Windows Hello, in the desktop only; the CLI denies such requests. While Windows Hello cannot be used, they cannot be approved, and turning this off asks for Windows Hello too.";

    /// <summary>Asks the Host to require Windows Hello or not; it returns once the Host has the owner's answer.</summary>
    public async Task SetHelloAsync(bool required, CancellationToken cancellationToken)
    {
        if (!CanChangeHello || required == HelloRequired)
        {
            return;
        }

        _ui.Post(() => Busy(true, string.Empty));
        string note;
        try
        {
            PolicyBody policy = await _connection.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody(HelloRequired: required), cancellationToken).ConfigureAwait(false);
            _ui.Post(() => Show(policy));
            note = policy.HelloRequired == true ? "Windows Hello is now asked for." : "Windows Hello is no longer asked for.";
        }
        catch (HostCallException refused)
        {
            note = "Nothing changed: " + refused.Message;
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException)
        {
            note = "The change could not be sent: " + ended.Message;
        }

        _ui.Post(() => Busy(false, note));
    }

    /// <summary>The mode in force, in words.</summary>
    public string ModeWords => Words(Mode);

    /// <summary>
    /// What a mode means, in one line: the levels the Host offers since 2026-12-03 (Standard, its default; Full access; Locked down) in
    /// the words of their rows, then the older modes. An unknown word has none, and <see cref="SetAsync"/> sends nothing for it.
    /// </summary>
    public static string Words(string mode) => mode switch
    {
        "standard" or "full-access" or "locked-down" => AccessLevel.All.First(level => string.Equals(level.Key, mode, StringComparison.Ordinal)) is var level ? level.Label + ": " + char.ToLowerInvariant(level.Description[0]) + level.Description[1..] + "." : string.Empty,
        "interactive" => "Interactive: the model reads freely, and asks before each write, each command that can write and each web request.",
        "autonomous" => "Autonomous: the model writes and runs commands without asking, and asks the first time it reaches a site; host-control actions and writes in a tainted session still ask.",
        "read-only" => "Read only: the model reads and runs read-only commands; nothing is written and nothing reaches the web.",
        _ => string.Empty,
    };

    /// <summary>Reads the policy's mode from the Host.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        PolicyBody policy = await _connection.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Show(policy));
    }

    /// <summary>Asks the Host to change the mode to <paramref name="mode"/>; it returns once the Host has the owner's answer.</summary>
    public async Task SetAsync(string mode, CancellationToken cancellationToken)
    {
        if (!CanChange || string.Equals(mode, Mode, StringComparison.Ordinal) || Words(mode).Length == 0)
        {
            return;
        }

        _ui.Post(() => Busy(true, string.Empty));
        string note;
        try
        {
            PolicyBody policy = await _connection.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody(Mode: mode), cancellationToken).ConfigureAwait(false);
            _ui.Post(() => Show(policy));
            note = "The mode is now " + UiMessages.ModeName(policy.Mode) + (policy.Voided is > 0 ? $"; {policy.Voided} waiting request(s) were withdrawn." : ".");
        }
        catch (HostCallException refused)
        {
            note = "Nothing changed: " + refused.Message;
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException)
        {
            note = "The change could not be sent: " + ended.Message;
        }

        _ui.Post(() => Busy(false, note));
    }

    /// <summary>The access levels the Host offers, as the wire spells them, the default first; null from a Host before them.</summary>
    public IReadOnlyList<string>? Levels { get; private set; }

    private void Show(PolicyBody policy)
    {
        Levels = policy.Levels;
        Mode = UiMessages.ModeName(policy.Mode);
        HelloRequired = policy.HelloRequired == true;
        OnPropertyChanged(nameof(ModeWords));
    }

    private void Busy(bool busy, string note)
    {
        IsBusy = busy;
        Note = note;
        OnPropertyChanged(nameof(CanChange));
        OnPropertyChanged(nameof(CanChangeHello));
    }
}
