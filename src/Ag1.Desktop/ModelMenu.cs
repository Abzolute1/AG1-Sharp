using System.ComponentModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Menus;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop;

/// <summary>
/// The model menu under the composer (audit 2026-12-02, P1 and P11; v11, stage D). Its chip says the selected session's model and
/// effort as <c>model.list</c> for that session says. Its menu, made as it opens, is one small column: the models the owner keeps
/// shown, the session's checked and the others with their number key (1 to 9 choose while the menu is open); "Effort" with the level,
/// which opens the effort slider in place; "More models", grouped by provider, when some are not listed; and "Manage models…".
/// Choosing sends <c>model.set</c> for the session, which is the owner's: the menu says so when this window is not, says that a change
/// takes effect at the next turn while one runs, and says the Host's words when it refuses. Never a key's reference: the Host sends none.
/// </summary>
internal sealed class ModelMenu
{
    private readonly ShellViewModel _shell;
    private readonly ComposerParts _parts;
    private readonly Action<string> _showPage;
    private readonly MenuSheet _sheet;
    private ModelChoices _choices = ModelChoices.None;
    private string? _readFor;

    public ModelMenu(ShellViewModel shell, ComposerParts parts, Action<string> showPage)
    {
        _shell = shell;
        _parts = parts;
        _showPage = showPage;
        _sheet = new MenuSheet(parts.ModelButton, parts.Card, Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.TopEdgeAlignedRight, MenuSheet.Narrow, Main) { OwnKeys = Number };

        // A local server started after the app connected, or a choice made elsewhere: read again each time the menu opens.
        _sheet.Opened = () =>
        {
            Faults.Run(() => ReadAsync(rebuild: true));
            MenuOpened?.Invoke();
        };
        shell.PropertyChanged += OnShellChanged;
    }

    /// <summary>What the chip says instead of the model while the local server is started (plan revision 139); null otherwise.</summary>
    public string? Status
    {
        get;
        set
        {
            field = value;
            Show();
        }
    }

    /// <summary>Why the local model did not start, shown first in the menu (plan revision 142); null when it did.</summary>
    public string? LocalProblem { get; set; }

    /// <summary>What the chip says now, for the palette's "Switch model…".</summary>
    public string Label => _parts.ModelLabel.Text;

    /// <summary>The model the selected session talks to, as the menu last read it; null when it has none or nothing was read yet.</summary>
    public ModelChoice? Current => _choices.Current;

    /// <summary>Whether the menu has read the selected session's model at least once.</summary>
    public bool Read => !ReferenceEquals(_choices, ModelChoices.None);

    /// <summary>Opens the menu from its chip, with the keyboard in it.</summary>
    public void Open() => _sheet.Open();

    /// <summary>The menu opened: the composer starts the local model server when it is in use and does not answer (plan revision 139).</summary>
    public Action? MenuOpened { get; set; }

    /// <summary>The model the selected session talks to was read again or chosen (images of 2026-12-04: whether it sees).</summary>
    public Action? Changed { get; set; }

    private bool CanChoose => _shell.ModelsPage is { CanChoose: true } && _shell.SelectedSession is { IsClosed: false };

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        bool newPage = string.Equals(args.PropertyName, nameof(ShellViewModel.ModelsPage), StringComparison.Ordinal);
        bool otherSession = string.Equals(args.PropertyName, nameof(ShellViewModel.SelectedSession), StringComparison.Ordinal) && !string.Equals(_readFor, Key(), StringComparison.Ordinal);
        if (newPage || otherSession)
        {
            Faults.Run(() => ReadAsync(rebuild: false));
        }
    }

    /// <summary>Which session's model is read: the selected one's, or new sessions' when none is open or it is closed.</summary>
    private string Key() => _shell.SelectedSession is { IsClosed: false } session ? session.SessionId : string.Empty;

    private async Task ReadAsync(bool rebuild)
    {
        if (_shell.ModelsPage is not { } models)
        {
            return;
        }

        string key = Key();
        _readFor = key;
        try
        {
            ModelListBody listed = await models.ReadAsync(key.Length == 0 ? null : SessionId.Parse(key), CancellationToken.None).ConfigureAwait(true);
            if (!string.Equals(key, Key(), StringComparison.Ordinal))
            {
                // Another session was chosen meanwhile; its own read follows.
                return;
            }

            ModelChoices before = _choices;
            _choices = await ModelChoices.OfAsync(listed, Hosting.LocalModelServer.Plans, CancellationToken.None).ConfigureAwait(true);
            Show();
            Changed?.Invoke();

            // An open menu is made again only when what it offers changed: nothing moves under the pointer for nothing.
            if (rebuild && !string.Equals(before.Signature, _choices.Signature, StringComparison.Ordinal))
            {
                _sheet.Rebuild();
            }
        }
        catch (Exception refused) when (refused is HostCallException or IOException or ObjectDisposedException)
        {
            // The session closed or the connection ended; the chip keeps what it said, and the next read corrects it.
        }
    }

    /// <summary>The chip: the model's name, and the level in a muted word after it where the model has levels.</summary>
    private void Show()
    {
        string label = Status ?? (_choices.Current is not null ? _choices.Label : _shell.ModelsPage?.Profiles.FirstOrDefault(static card => card.InUse)?.ShownModel ?? "No model");
        // A model whose thinking is a plain on and off says "Thinking" while it is on, and nothing while it is off: "On" alone
        // beside a model's name says nothing (the session view of 2026-12-03).
        string effort = Status is not null ? string.Empty
            : _choices.Reasoning.Kind == ReasoningKind.Toggle ? (_choices.EffortIndex == 1 ? "Thinking" : string.Empty)
            : _choices.EffortLabel;
        _parts.ModelLabel.Text = label;
        _parts.ModelEffort.Text = effort;
        _parts.ModelEffort.Visibility = effort.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetName(_parts.ModelButton, "Model: " + label + (effort.Length > 0 ? ", effort: " + effort : string.Empty));
        ToolTipService.SetToolTip(_parts.ModelButton, LocalProblem ?? (_choices.Current is { } current ? current.Name + " · " + current.Detail : null));
    }

    /// <summary>The menu's first page.</summary>
    private StackPanel Main()
    {
        var page = new StackPanel();
        bool canChoose = CanChoose;
        foreach (TextBlock note in Notes())
        {
            page.Children.Add(note);
        }

        IReadOnlyList<ModelChoice> main = _choices.Main;
        for (int index = 0; index < main.Count; index++)
        {
            ModelChoice choice = main[index];
            MenuRow row = MenuRow.Choice(choice.Name, choice.Where, choice.InUse, (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), choice.AutomationId, choice.AccessibleName);
            row.IsEnabled = canChoose;
            string id = choice.Id;
            row.Run = () => _sheet.Close(() => Faults.Run(() => ChooseAsync(id, effort: null)));
            page.Children.Add(row);
        }

        bool levels = _choices.OffersEffort;
        bool toggle = _choices.Reasoning.Kind == ReasoningKind.Toggle && _choices.Reasoning.Levels.Count == 2;
        IReadOnlyList<(string Provider, IReadOnlyList<ModelChoice> Models)> more = _choices.More;
        if (levels || toggle || more.Count > 0)
        {
            page.Children.Add(MenuRow.Rule());
        }

        if (levels)
        {
            MenuRow effort = MenuRow.Opener("Effort", _choices.EffortLabel, "composer.model.effort", "Effort: " + _choices.EffortLabel);
            effort.IsEnabled = canChoose;
            effort.Run = () => _sheet.Push(EffortPage());
            page.Children.Add(effort);
        }
        else if (toggle)
        {
            page.Children.Add(ThinkingSwitch(canChoose));
        }

        if (_choices.Current is { Ultra: true } && _shell.SelectedSession is { IsClosed: false } session)
        {
            // Ultra (the owner's decision of 2026-12-03): only where the model offers it, never greyed out where it does not.
            page.Children.Add(MenuRow.Rule());
            page.Children.Add(UltraSwitch(session, canChoose));
        }

        if (more.Count > 0)
        {
            MenuRow opener = MenuRow.Opener("More models", string.Empty, "composer.model.more", "More models");
            opener.Run = () => _sheet.Push(MorePage(more, canChoose));
            page.Children.Add(opener);
        }

        page.Children.Add(MenuRow.Rule());
        if (_shell.ModelsPage is { } models && models.Profiles.FirstOrDefault(static card => card.InUse) is { Profile.NeedsKey: true } needing && models.Secrets.EntryFor(needing.Id) is { Present: false })
        {
            MenuRow key = MenuRow.Action("Set the API key…", "composer.model.key");
            key.Run = () => _sheet.Close(() => _showPage("models"));
            page.Children.Add(key);
        }

        MenuRow manage = MenuRow.Action("Manage models…", "composer.model.manage");
        manage.Run = () => _sheet.Close(() => _showPage("models"));
        page.Children.Add(manage);
        return page;
    }

    /// <summary>What the menu says before its choices: why the local model did not start, the store's problem, why the choices are off.</summary>
    private List<TextBlock> Notes()
    {
        var notes = new List<TextBlock>();
        if (LocalProblem is { } local)
        {
            notes.Add(MenuRow.Note(local, "composer.model.problem"));
        }

        if (Read && _choices.Current is null && _shell.SelectedSession is { IsClosed: false })
        {
            notes.Add(MenuRow.Note("Choose a model for this chat, then send your message", "composer.model.none"));
        }

        if (_choices.Problem is { } problem)
        {
            notes.Add(MenuRow.Note("The model list has a problem: " + problem, "composer.model.store"));
        }

        if (_shell.ModelsPage is { CanChoose: false })
        {
            notes.Add(MenuRow.Note("Only the owner's window can change the model", "composer.model.not-owner"));
        }
        else if (_shell.SelectedSession is { IsClosed: false, IsRunning: true } || (_shell.SelectedSession is { IsClosed: false } && _shell.Conversation is { IsSending: true }))
        {
            notes.Add(MenuRow.Note("A change takes effect at the next turn", "composer.model.next-turn"));
        }

        return notes;
    }

    /// <summary>The effort popover, in place of the menu: the level's name over the model's, the slider, and its two ends in words.</summary>
    private StackPanel EffortPage()
    {
        ReasoningLevels reasoning = _choices.Reasoning;
        string model = _choices.Label;
        var slider = new EffortSlider([.. reasoning.Levels.Select(static level => level.Label)], _choices.EffortIndex) { IsEnabled = CanChoose };
        AutomationProperties.SetAutomationId(slider, "composer.model.effort.slider");
        AutomationProperties.SetName(slider, "Effort for " + model);
        TextBlock level = MenuRow.Text(slider.ValueText, "Ag1TextUiMedium", "Ag1ForegroundBrush");
        level.FontFamily = (Microsoft.UI.Xaml.Media.FontFamily)Application.Current.Resources["Ag1InterfaceFontSemiBold"];
        level.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        level.HorizontalAlignment = HorizontalAlignment.Center;
        AutomationProperties.SetAutomationId(level, "composer.model.effort.level");
        AutomationProperties.SetLiveSetting(level, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        TextBlock name = MenuRow.Text(model, "Ag1TextCaption", "Ag1SubtleForegroundBrush");
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var heading = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        heading.Children.Add(level);
        heading.Children.Add(name);
        var ends = new Grid();
        ends.Children.Add(MenuRow.Text("Faster", "Ag1TextCaption", "Ag1SubtleForegroundBrush"));
        TextBlock longer = MenuRow.Text("Thinks longer", "Ag1TextCaption", "Ag1SubtleForegroundBrush");
        longer.HorizontalAlignment = HorizontalAlignment.Right;
        ends.Children.Add(longer);
        var page = new StackPanel { Spacing = 12, Padding = new Thickness(12, 8, 12, 4), Tag = slider };
        AutomationProperties.SetName(page, "Effort");
        page.Children.Add(heading);
        page.Children.Add(slider);
        page.Children.Add(ends);
        slider.Moved += _ => level.Text = slider.ValueText;
        slider.Committed += index =>
        {
            string key = reasoning.Levels[index].Key;
            if (_choices.InUse is { } profile && !string.Equals(key, _choices.Effort, StringComparison.Ordinal))
            {
                Faults.Run(() => ChooseAsync(profile, key));
            }
        };
        slider.KeyDown += (_, args) =>
        {
            if (args.Key == Windows.System.VirtualKey.Back)
            {
                _sheet.Pop();
                args.Handled = true;
            }
        };
        return page;
    }

    /// <summary>The page of the models not listed at the top, grouped by provider, with a row back.</summary>
    private StackPanel MorePage(IReadOnlyList<(string Provider, IReadOnlyList<ModelChoice> Models)> more, bool canChoose)
    {
        var page = new StackPanel();
        MenuRow back = MenuRow.Back("More models", "composer.model.more.back");
        back.Run = _sheet.Pop;
        page.Children.Add(back);
        foreach ((string provider, IReadOnlyList<ModelChoice> models) in more)
        {
            page.Children.Add(MenuRow.Heading(provider));
            foreach (ModelChoice choice in models)
            {
                MenuRow row = MenuRow.Choice(choice.Name, string.Empty, choice.InUse, string.Empty, choice.AutomationId, choice.AccessibleName);
                row.IsEnabled = canChoose;
                string id = choice.Id;
                row.Run = () => _sheet.Close(() => Faults.Run(() => ChooseAsync(id, effort: null)));
                page.Children.Add(row);
            }
        }

        return page;
    }

    /// <summary>For a model whose thinking is a plain on and off: a row with a switch, which sends the level it turns to.</summary>
    private Grid ThinkingSwitch(bool canChoose)
    {
        ReasoningLevels reasoning = _choices.Reasoning;
        var toggle = new ToggleSwitch
        {
            Style = (Style)Application.Current.Resources["Ag1Switch"],
            IsOn = _choices.EffortIndex == 1,
            IsEnabled = canChoose,
            OnContent = string.Empty,
            OffContent = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        AutomationProperties.SetAutomationId(toggle, "composer.model.thinking");
        AutomationProperties.SetName(toggle, "Thinking");
        toggle.Toggled += (_, _) =>
        {
            if (_choices.InUse is { } profile)
            {
                string key = reasoning.Levels[toggle.IsOn ? 1 : 0].Key;
                Faults.Run(() => ChooseAsync(profile, key));
            }
        };
        var row = new Grid { Height = 32, Padding = new Thickness(12, 0, 8, 0) };
        row.Children.Add(MenuRow.Text("Thinking", "Ag1TextUi", "Ag1ForegroundBrush"));
        row.Children.Add(toggle);
        return row;
    }

    /// <summary>The Ultra switch: several agents plan, build and check the session's next turns; its one line of what it costs.</summary>
    private StackPanel UltraSwitch(SessionItem session, bool canChoose)
    {
        var toggle = new ToggleSwitch
        {
            Style = (Style)Application.Current.Resources["Ag1Switch"],
            IsOn = session.Facts.Ultra,
            IsEnabled = canChoose,
            OnContent = string.Empty,
            OffContent = string.Empty,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        AutomationProperties.SetAutomationId(toggle, "composer.model.ultra");
        AutomationProperties.SetName(toggle, "Ultra: several agents plan, build and check the work. Uses more of your model.");
        string id = session.SessionId;
        toggle.Toggled += (_, _) => Faults.Run(() => _shell.Care.SetUltraAsync(id, toggle.IsOn));
        var row = new Grid { Height = 32, Padding = new Thickness(12, 0, 8, 0) };
        row.Children.Add(MenuRow.Text("Ultra", "Ag1TextUi", "Ag1ForegroundBrush"));
        row.Children.Add(toggle);
        TextBlock helper = MenuRow.Text("Several agents plan, build and check the work. Uses more of your model.", "Ag1TextCaption", "Ag1MutedForegroundBrush");
        helper.TextWrapping = TextWrapping.Wrap;
        helper.Margin = new Thickness(12, 0, 12, 8);
        var block = new StackPanel();
        block.Children.Add(row);
        block.Children.Add(helper);
        return block;
    }

    /// <summary>1 to 9 choose the listed models while the menu is open.</summary>
    private bool Number(string key)
    {
        if (KeySteps.Number(key) is not int index || index >= _choices.Main.Count || !CanChoose)
        {
            return false;
        }

        string id = _choices.Main[index].Id;
        _sheet.Close(() => Faults.Run(() => ChooseAsync(id, effort: null)));
        return true;
    }

    /// <summary>Chooses <paramref name="profile"/> and <paramref name="effort"/> for the selected session through <c>model.set</c>.</summary>
    private async Task ChooseAsync(string profile, string? effort)
    {
        if (_shell.ModelsPage is not { } models || _shell.SelectedSession is not { IsClosed: false } session)
        {
            return;
        }

        try
        {
            ModelListBody listed = await models.UseAsync(profile, SessionId.Parse(session.SessionId), effort, CancellationToken.None).ConfigureAwait(true);
            if (string.Equals(Key(), session.SessionId, StringComparison.Ordinal))
            {
                _choices = await ModelChoices.OfAsync(listed, Hosting.LocalModelServer.Plans, CancellationToken.None).ConfigureAwait(true);
                Show();
                Changed?.Invoke();

                // Choosing the model on this PC starts its server at once, so it is loading while the message is written.
                MenuOpened?.Invoke();
            }
        }
        catch (HostCallException refused)
        {
            PickerMenus.Refused(_parts.ModelButton, "The model was not changed.", refused.Message);
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException)
        {
            PickerMenus.Refused(_parts.ModelButton, "The model was not changed.", "The connection to the background service ended before it answered.");
        }
    }
}
