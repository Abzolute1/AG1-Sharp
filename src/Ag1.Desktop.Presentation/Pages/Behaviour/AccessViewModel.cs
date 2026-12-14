using System.Collections.ObjectModel;
using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Access: how freely the model works, as the Host's policy holds it (<c>policy.get</c>), one row per level the Host offers
/// (<see cref="AccessLevel.For"/>), each with its one line; a choice is <c>policy.set</c>, which the Host confirms in the approval sheet,
/// and the level shown is always the Host's answer. Full access is confirmed in place first, in plain words, before it is asked for.
/// Then the owner's "Approval cards" (2026-12-13, <c>session.settings</c> with no session): Small, one line with the details a click away,
/// the default; or Full, everything on the card before the owner can approve. Under it, read only, the folders and toolchains the model may
/// use (<c>workspace.list</c>), changed in Folders and tools.
/// </summary>
public sealed partial class AccessViewModel : SettingsPageModel
{
    /// <summary>The key of Full access.</summary>
    public const string FullAccess = "full-access";

    /// <summary>The key of Standard, the Host's default level.</summary>
    public const string DefaultLevel = "standard";

    /// <summary>The levels the Host offers since the access levels of 2026-12-03, in the page's order: Standard, the default, first.</summary>
    public static IReadOnlyList<string> HostLevels { get; } = [DefaultLevel, FullAccess, "locked-down"];

    /// <summary>What Full access means, said once before it is asked for.</summary>
    public const string FullAccessWarning = "Commands may run with your own rights, outside the sandbox. Everything is still recorded and can be stopped.";

    public AccessViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : this(calls, ui, HostLevels)
    {
    }

    /// <summary>A page offering the levels of <paramref name="modes"/>, as the Host names them, in their order.</summary>
    public AccessViewModel(ISettingsCalls calls, IUiDispatcher ui, IReadOnlyList<string> modes)
        : base(calls, ui)
    {
        ArgumentNullException.ThrowIfNull(modes);
        IReadOnlyList<AccessLevel> named = AccessLevel.For(modes);
        Levels = [.. modes.Distinct(StringComparer.Ordinal).Select(mode => named.FirstOrDefault(level => level.IsMode && string.Equals(level.Key, mode, StringComparison.Ordinal))).OfType<AccessLevel>()];
    }

    /// <summary>The levels the Host offers, in the order it gives them: Standard, the default, first, then Full access, then Locked down.</summary>
    public IReadOnlyList<AccessLevel> Levels { get; }

    /// <summary>Whether <paramref name="level"/> is the Host's default, which the page marks with a quiet "Default".</summary>
    public static bool IsDefault(AccessLevel level) => string.Equals(level?.Key, DefaultLevel, StringComparison.Ordinal);

    /// <summary>The level in force, as the wire spells it; empty until read.</summary>
    [ObservableProperty]
    public partial string Mode { get; private set; } = string.Empty;

    /// <summary>The level waiting for the confirmation in place; null when none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    public partial AccessLevel? Confirming { get; private set; }

    /// <summary>Whether a change waits for the approval sheet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    public partial bool IsBusy { get; private set; }

    /// <summary>Whether the owner's approval cards are small, the default; false once they chose Full.</summary>
    [ObservableProperty]
    public partial bool SmallCards { get; private set; } = true;

    /// <summary>Whether the Host told the approval cards; the row is not drawn until it did.</summary>
    [ObservableProperty]
    public partial bool HasCards { get; private set; }

    /// <summary>The folders the model may work in, as the Host lists them.</summary>
    public ObservableCollection<string> Folders { get; } = [];

    /// <summary>The toolchain folders it may run from, read only.</summary>
    public ObservableCollection<string> Toolchains { get; } = [];

    /// <summary>Why the folders could not be read, in plain words; empty otherwise.</summary>
    [ObservableProperty]
    public partial string FoldersProblem { get; private set; } = string.Empty;

    /// <summary>Whether the confirmation in place shows.</summary>
    public bool IsConfirming => Confirming is not null;

    /// <summary>Whether a level can be chosen now: the owner's window, nothing waiting.</summary>
    public bool CanChoose => CanChange && !IsBusy;

    /// <summary>Why nothing can be chosen here; null when it can.</summary>
    public string? Locked => CanChange ? null : BehaviourWords.NotOwner;

    /// <summary>The level in force, by its name; empty until read.</summary>
    public string ModeLabel => Levels.FirstOrDefault(level => string.Equals(level.Key, Mode, StringComparison.Ordinal))?.Label ?? string.Empty;

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        PolicyBody policy = await Calls.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        Ui.Post(() => Show(policy));
        try
        {
            SessionSettingsBody settings = await Calls.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), cancellationToken).ConfigureAwait(false);
            Ui.Post(() => TakeCards(settings));
        }
        catch (HostCallException)
        {
            // A Host before the approval cards (2026-12-13) has none to tell: the row is left out.
        }

        try
        {
            WorkspaceListBody listed = await Calls.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            Ui.Post(() =>
            {
                Fill(Folders, listed.Workspaces.Select(static workspace => workspace.RootPath));
                Fill(Toolchains, listed.Toolchains ?? []);
                FoldersProblem = string.Empty;
            });
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => FoldersProblem = "The folders could not be read. " + Plain(refused));
        }

        return false;
    }

    /// <summary>
    /// Chooses <paramref name="key"/>: Full access first waits for the confirmation in place; any other level is asked for at once, and the
    /// Host confirms it in the approval sheet.
    /// </summary>
    public Task ChooseAsync(string key, CancellationToken cancellationToken)
    {
        AccessLevel? level = Levels.FirstOrDefault(level => string.Equals(level.Key, key, StringComparison.Ordinal));
        if (level is null || !CanChoose || string.Equals(key, Mode, StringComparison.Ordinal))
        {
            Confirming = null;
            return Task.CompletedTask;
        }

        if (string.Equals(key, FullAccess, StringComparison.Ordinal))
        {
            ClearNote();
            Confirming = level;
            return Task.CompletedTask;
        }

        Confirming = null;
        return SendAsync(level, cancellationToken);
    }

    /// <summary>The confirmation in place was accepted: Full access is asked for.</summary>
    public Task ConfirmAsync(CancellationToken cancellationToken)
    {
        AccessLevel? level = Confirming;
        Confirming = null;
        return level is null ? Task.CompletedTask : SendAsync(level, cancellationToken);
    }

    /// <summary>Sets the approval cards to small or full; nothing when they already are, or this window may not change them.</summary>
    public async Task ChooseCardsAsync(bool small, CancellationToken cancellationToken)
    {
        if (!CanChange || small == SmallCards)
        {
            return;
        }

        try
        {
            SessionSettingsBody now = await Calls.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(ApprovalCards: small ? ApprovalCards.Small : ApprovalCards.Full), cancellationToken).ConfigureAwait(false);
            Ui.Post(() =>
            {
                TakeCards(now);
                Note = SmallCards ? "Saved. Approval cards open as one line." : "Saved. Approval cards show everything before you can approve.";
            });
        }
        catch (HostCallException refused)
        {
            // The choice the owner clicked was not kept: the page is told to show the kept one again, or it would show the refused one.
            Ui.Post(() =>
            {
                Note = "Nothing changed. " + Plain(refused);
                OnPropertyChanged(nameof(SmallCards));
            });
        }
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        base.OnEvent(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, AgentMethods.Changed, StringComparison.Ordinal)
            && IpcBody.Decode<SessionSettingsBody>(envelope.Body) is { SessionId: null } changed)
        {
            Ui.Post(() => TakeCards(changed));
        }
    }

    private void TakeCards(SessionSettingsBody settings)
    {
        SmallCards = !string.Equals(settings.ApprovalCards, ApprovalCards.Full, StringComparison.Ordinal);
        HasCards = true;
    }

    /// <summary>The confirmation in place was turned down: nothing changes.</summary>
    public void Cancel() => Confirming = null;

    private async Task SendAsync(AccessLevel level, CancellationToken cancellationToken)
    {
        Ui.Post(() =>
        {
            IsBusy = true;
            Note = "Confirm the change in the approval sheet.";
        });
        try
        {
            PolicyBody policy = await Calls.CallAsync<PolicySetBody, PolicyBody>(UiMethods.PolicySet, new PolicySetBody(Mode: level.Key), cancellationToken).ConfigureAwait(false);
            Ui.Post(() =>
            {
                Show(policy);
                Note = Done(policy);
            });
        }
        catch (HostCallException refused)
        {
            Ui.Post(() => Note = "Nothing changed. " + Plain(refused));
        }
        finally
        {
            Ui.Post(() => IsBusy = false);
        }
    }

    /// <summary>The quiet word after a change: the level in force, and the waiting requests it withdrew.</summary>
    private string Done(PolicyBody policy)
    {
        string label = Levels.FirstOrDefault(level => string.Equals(level.Key, UiMessages.ModeName(policy.Mode), StringComparison.Ordinal))?.Label ?? UiMessages.ModeName(policy.Mode);
        return "Saved. The level is now " + label + (policy.Voided is > 0 and var voided
            ? string.Create(CultureInfo.InvariantCulture, $"; {voided} waiting {(voided == 1 ? "request was" : "requests were")} withdrawn.")
            : ".");
    }

    private void Show(PolicyBody policy)
    {
        Mode = UiMessages.ModeName(policy.Mode);
        OnPropertyChanged(nameof(ModeLabel));
    }

    private static void Fill(ObservableCollection<string> into, IEnumerable<string> items)
    {
        into.Clear();
        foreach (string item in items)
        {
            into.Add(item);
        }
    }
}
