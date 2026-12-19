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
    private int _version;

    private bool CurrentRead(string key, int version) => version == _version && string.Equals(key, Key(), StringComparison.Ordinal);

    public ModelMenu(ShellViewModel shell, ComposerParts parts, Action<string> showPage)
    {
        _shell = shell;
        _parts = parts;
        parts.Card.SizeChanged += (_, _) => ShowEffort();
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

    private Views.ImageComposer? _images;
    private DisplayPreferences? _preferences;
    private Action<bool>? _selectImage;

    public void IncludeImages(Views.ImageComposer images, DisplayPreferences preferences, Action<bool> select)
    {
        (_images, _preferences, _selectImage) = (images, preferences, select);
        images.OnChange += Show;
        Show();
    }

    /// <summary>The model the selected session talks to was read again or chosen (images of 2026-12-04: whether it sees).</summary>
    public Action? Changed { get; set; }

    private bool CanChoose => _images?.Editor?.CanSwitch != false && _shell.ModelsPage is { CanChoose: true } && _shell.SelectedSession is not { IsClosed: true };

    private void OnShellChanged(object? sender, PropertyChangedEventArgs args)
    {
        bool newPage = string.Equals(args.PropertyName, nameof(ShellViewModel.ModelsPage), StringComparison.Ordinal);
        bool otherSession = string.Equals(args.PropertyName, nameof(ShellViewModel.SelectedSession), StringComparison.Ordinal) && !string.Equals(_readFor, Key(), StringComparison.Ordinal);
        if (newPage || otherSession)
        {
            // Close submenus too. A stale slider must never change a different session.
            _sheet.Close();
            _version++;
            _readFor = null;
            _choices = ModelChoices.None;
            Show();
            Changed?.Invoke();
            Faults.Run(() => ReadAsync(rebuild: false));
        }
    }

    /// <summary>Which session's model is read: the selected one's, or new sessions' when none is open or it is closed.</summary>
    private string Key() => _shell.SelectedSession is { IsClosed: false } session ? session.SessionId : string.Empty;

    /// <summary>Reads the selected session's model, or the default for the chat that has not been created yet.</summary>
    public void Refresh() => Faults.Run(() => ReadAsync(rebuild: false));

    private async Task ReadAsync(bool rebuild)
    {
        if (_shell.ModelsPage is not { } models)
        {
            return;
        }

        string key = Key();
        int version = ++_version;
        if (!string.Equals(_readFor, key, StringComparison.Ordinal))
        {
            _choices = ModelChoices.None;
            _readFor = key;
            Show();
        }
        try
        {
            ModelListBody listed = await models.ReadAsync(key.Length == 0 ? null : SessionId.Parse(key), CancellationToken.None).ConfigureAwait(true);
            if (!CurrentRead(key, version))
            {
                // Another session was chosen meanwhile; its own read follows.
                return;
            }

            ModelChoices before = _choices;
            ModelChoices choices = await ModelChoices.OfAsync(listed, Hosting.LocalModelServer.Plans, CancellationToken.None).ConfigureAwait(true);
            if (!CurrentRead(key, version))
            {
                return;
            }

            _choices = choices;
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
            if (CurrentRead(key, version))
            {
                _choices = ModelChoices.None with { Problem = "Could not read the current model. Reopen this menu to retry. " + refused.Message };
                Show();
                Changed?.Invoke();
                if (rebuild)
                {
                    _sheet.Rebuild();
                }
            }
        }
    }

    /// <summary>The chip: the model's name, and the level in a muted word after it where the model has levels.</summary>
    private void Show()
    {
        if (_images?.Editor is { } image)
        {
            string selectedName = image.Cloud ? "OpenAI Image" : "Local image";
            _parts.ModelLabel.Text = selectedName;
            _parts.ModelEffort.Text = string.Empty;
            ShowEffort();
            AutomationProperties.SetName(_parts.ModelButton, "Model: " + selectedName);
            ToolTipService.SetToolTip(_parts.ModelButton, image.Cloud ? _preferences?.Images.Model : "Image model on this PC");
            return;
        }

        string label = Status ?? (!Read ? "Loading model…" : _choices is { InUse: null, Problem: not null } ? "Check model" : _choices.Label);
        // A model whose thinking is a plain on and off says "Thinking" while it is on, and nothing while it is off: "On" alone
        // beside a model's name says nothing (the session view of 2026-12-03).
        string effort = Status is not null ? string.Empty
            : _choices.Reasoning.Kind == ReasoningKind.Toggle ? (_choices.EffortIndex == 1 ? "Thinking" : string.Empty)
            : _choices.EffortLabel;
        _parts.ModelLabel.Text = Status is null && Read && _choices.Current is { } selected
            && !_choices.Profiles.Any(profile => !profile.InUse && string.Equals(profile.ComposerName, selected.ComposerName, StringComparison.OrdinalIgnoreCase))
                ? selected.ComposerName : label;
        _parts.ModelEffort.Text = effort;
        ShowEffort();
        AutomationProperties.SetName(_parts.ModelButton, "Model: " + label + (effort.Length > 0 ? ", effort: " + effort : string.Empty));
        ToolTipService.SetToolTip(_parts.ModelButton, LocalProblem ?? (_choices.Current is { } current ? current.Name + " · " + current.Detail : null));
    }

    private void ShowEffort()
    {
        _parts.ModelEffort.Visibility = _parts.Card.ActualWidth >= 440 && _parts.ModelEffort.Text.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The menu's first page.</summary>
    private StackPanel Main()
    {
        var page = new StackPanel();
        bool canChoose = CanChoose;
        string target = Key();
        var pages = new ModelMenuPages(_sheet, _choices, (id, effort) => Faults.Run(() => ChooseAsync(target, id, effort)),
            enabled => Faults.Run(() => SetUltraAsync(target, enabled)));
        foreach (TextBlock note in Notes())
        {
            page.Children.Add(note);
        }

        IReadOnlyList<ModelChoice> main = _choices.Main;
        for (int index = 0; index < main.Count; index++)
        {
            ModelChoice choice = main[index];
            MenuRow row = MenuRow.Choice(choice.Name, choice.Where, choice.InUse && _images?.Editor is null, (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), choice.AutomationId, choice.AccessibleName);
            row.IsEnabled = canChoose && (!_choices.FixedForNewChats || choice.InUse && _images?.Editor is not null);
            string id = choice.Id;
            row.Run = () => _sheet.Close(() => Faults.Run(() => ChooseAsync(target, id, effort: null)));
            page.Children.Add(row);
        }

        bool levels = _images?.Editor is null && _choices.OffersEffort;
        bool toggle = _images?.Editor is null && _choices.Reasoning.Kind == ReasoningKind.Toggle && _choices.Reasoning.Levels.Count == 2;
        IReadOnlyList<(string Provider, IReadOnlyList<ModelChoice> Models)> more = _choices.More;
        if (levels || toggle || more.Count > 0)
        {
            page.Children.Add(MenuRow.Rule());
        }

        if (levels)
        {
            MenuRow effort = MenuRow.Opener("Effort", _choices.EffortLabel, "composer.model.effort", "Effort: " + _choices.EffortLabel);
            effort.IsEnabled = canChoose;
            effort.Run = () => _sheet.Push(pages.EffortPage(canChoose));
            page.Children.Add(effort);
        }
        else if (toggle)
        {
            page.Children.Add(pages.ThinkingSwitch(canChoose));
        }

        if (_images?.Editor is null && _choices.Current is { Ultra: true } && _shell.SelectedSession is { IsClosed: false } session)
        {
            // Ultra (the owner's decision of 2026-12-03): only where the model offers it, never greyed out where it does not.
            page.Children.Add(MenuRow.Rule());
            page.Children.Add(pages.UltraSwitch(session, canChoose));
        }

        if (more.Count > 0)
        {
            MenuRow opener = MenuRow.Opener("More models", string.Empty, "composer.model.more", "More models");
            opener.Run = () => _sheet.Push(pages.MorePage(more, canChoose && !_choices.FixedForNewChats));
            page.Children.Add(opener);
        }

        page.Children.Add(MenuRow.Rule());
        if (_images?.Editor is null && _shell.ModelsPage is { } models && models.Profiles.FirstOrDefault(static card => card.InUse) is { Profile.NeedsKey: true } needing && models.Secrets.EntryFor(needing.Id) is { Present: false })
        {
            MenuRow key = MenuRow.Action("Set the API key…", "composer.model.key");
            key.Run = () => _sheet.Close(() => _showPage("models"));
            page.Children.Add(key);
        }

        ImageChoices(page, target);

        MenuRow manage = MenuRow.Action("Manage models…", "composer.model.manage");
        manage.Run = () => _sheet.Close(() => _showPage("models"));
        page.Children.Add(manage);
        return page;
    }

    private void ImageChoices(StackPanel page, string target)
    {
        if (_selectImage is not { } select || _shell.SelectedSession is { IsClosed: true })
        {
            return;
        }

        void Add(bool cloud)
        {
            string name = cloud ? "OpenAI Image" : "Local image";
            var row = MenuRow.Choice(name, cloud ? "API charges apply" : "On this PC", _images?.Editor?.Cloud == cloud,
                string.Empty, cloud ? "composer.model.openai-image" : "composer.model.images", name);
            row.IsEnabled = _images?.Editor?.CanSwitch != false && _shell.ModelsPage?.CanChoose != false && _shell.Conversation is not { IsRunning: true };
            row.Run = () => _sheet.Close(() =>
            {
                if (string.Equals(target, Key(), StringComparison.Ordinal) && (!cloud || _preferences?.Images.Cloud == true))
                {
                    select(cloud);
                }
            });
            page.Children.Add(row);
        }

        Add(cloud: false);
        if (_preferences?.Images.Cloud == true)
        {
            Add(cloud: true);
        }

        if (_images?.Editor is { } image && _choices.Current is null)
        {
            MenuRow back = MenuRow.Action("Back to chat", "composer.model.chat");
            back.IsEnabled = image.CanSwitch;
            back.Run = () => _sheet.Close(image.Leave);
            page.Children.Add(back);
        }
    }

    /// <summary>What the menu says before its choices: why the local model did not start, the store's problem, why the choices are off.</summary>
    private List<TextBlock> Notes()
    {
        var notes = new List<TextBlock>();
        if (_shell.SelectedSession is null)
        {
            string note = _choices.FixedForNewChats
                ? "AG1S_PROVIDER sets the model for new chats. You can switch models after the first message. To change the default, clear that setting and restart the background service."
                : "These choices set the defaults for new chats.";
            notes.Add(MenuRow.Note(note, "composer.model.defaults"));
        }

        if (_images?.Editor is null && LocalProblem is { } local)
        {
            notes.Add(MenuRow.Note(local, "composer.model.problem"));
        }

        if (_images?.Editor is null && Read && _choices.Current is null && _shell.SelectedSession is { IsClosed: false })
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

    /// <summary>1 to 9 choose the listed models while the menu is open.</summary>
    private bool Number(string key)
    {
        if (KeySteps.Number(key) is not int index || index >= _choices.Main.Count || !CanChoose || _choices.FixedForNewChats)
        {
            return false;
        }

        string target = Key();
        string id = _choices.Main[index].Id;
        _sheet.Close(() => Faults.Run(() => ChooseAsync(target, id, effort: null)));
        return true;
    }

    private bool CanApply(string target) => CanChoose && string.Equals(target, Key(), StringComparison.Ordinal) && string.Equals(target, _readFor, StringComparison.Ordinal);

    private async Task SetUltraAsync(string target, bool enabled)
    {
        if (CanApply(target) && target.Length > 0 && _choices.Current is { Ultra: true } && !await _shell.Care.SetUltraAsync(target, enabled).ConfigureAwait(true) && CanApply(target))
        {
            _sheet.Rebuild();
        }
    }

    private async Task ChooseAsync(string key, string profile, string? effort)
    {
        if (CanApply(key) && effort is null && _images?.Editor is { } current
            && string.Equals(profile, _choices.InUse, StringComparison.Ordinal))
        {
            current.Leave();
            Changed?.Invoke();
            return;
        }

        if (!CanApply(key) || _shell.ModelsPage is not { } models || (effort is null && _choices.FixedForNewChats)
            || (effort is not null && (!string.Equals(profile, _choices.InUse, StringComparison.Ordinal) || string.Equals(effort, _choices.Effort, StringComparison.Ordinal))))
        {
            return;
        }

        int version = ++_version;
        try
        {
            SessionId? session = key.Length == 0 ? null : SessionId.Parse(key);
            ModelListBody listed = await models.UseAsync(profile, session, effort, CancellationToken.None).ConfigureAwait(true);
            if (!CurrentRead(key, version))
            {
                return;
            }

            ModelChoices choices = await ModelChoices.OfAsync(listed, Hosting.LocalModelServer.Plans, CancellationToken.None).ConfigureAwait(true);
            if (CurrentRead(key, version))
            {
                _choices = choices;
                if (effort is null && string.Equals(profile, choices.InUse, StringComparison.Ordinal))
                {
                    _images?.Editor?.Leave();
                }

                Show();
                Changed?.Invoke();
                MenuOpened?.Invoke();
            }
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException)
        {
            if (CurrentRead(key, version))
            {
                _sheet.Close();
                PickerMenus.Refused(_parts.ModelButton, "Could not confirm the model choice. Checking it again.", failed.Message);
                await ReadAsync(rebuild: true).ConfigureAwait(true);
            }
        }
    }
}
