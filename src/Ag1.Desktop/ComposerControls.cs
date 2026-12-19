using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop;

/// <summary>
/// The pickers under the input (plan revision 88, C33; v11, stage C): the access picker on the left and the model picker on the
/// right, each the app's own menu opening upward from its button, keyboard navigable. How a message is sent, queued or stopped
/// is the composer's, not theirs: they only say what the next message will be sent with.
/// </summary>
internal sealed class ComposerControls
{
    private readonly AccessMenu _access;
    private readonly ModelMenu _model;

    public ComposerControls(ShellViewModel shell, ComposerParts parts, Action<string> showPage)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(parts);
        _access = new AccessMenu(shell, parts, showPage, () => _model?.Current?.Priced == true);
        _model = new ModelMenu(shell, parts, showPage);
        _ = SlashMenu.Attach(parts.Input, parts.Card, () => shell.Settings?.Calls);
    }

    /// <summary>What the model button says instead of the model while the local server is started (plan revision 139); null otherwise.</summary>
    public string? ModelStatus
    {
        get => _model.Status;
        set => _model.Status = value;
    }

    /// <summary>Why the local model did not start, shown first in the model menu (plan revision 142); null when it did.</summary>
    public string? ModelProblem
    {
        get => _model.LocalProblem;
        set => _model.LocalProblem = value;
    }

    /// <summary>The model the selected session talks to, as the menu last read it; null when it has none.</summary>
    public ModelChoice? CurrentModel => _model.Current;

    /// <summary>Whether the menu has read the selected session's model yet.</summary>
    public bool ModelRead => _model.Read;

    /// <summary>Whether the next message starts a plan-first goal.</summary>
    public bool PlanArmed => _access.PlanArmed;

    /// <summary>Whether the next message starts a goal that works at once (row D-P8-87).</summary>
    public bool GoalArmed => string.Equals(_access.Next, Presentation.Pages.AccessLevel.GoalKey, StringComparison.Ordinal);

    /// <summary>The goal options chosen for the selected session's folder.</summary>
    public Presentation.Goals.GoalChoice GoalChoice => _access.GoalChoice;

    /// <summary>What the model button says, for the palette.</summary>
    public string ModelLabel => _model.Label;

    /// <summary>What the access button says, for the palette.</summary>
    public string AccessLabel => _access.Label;

    /// <summary>A message was sent: Plan held for that one message only.</summary>
    public void Sent() => _access.Sent();

    /// <summary>The model menu opened (plan revision 139).</summary>
    public Action? ModelOpened
    {
        get => _model.MenuOpened;
        set => _model.MenuOpened = value;
    }

    /// <summary>The selected session's model was read again or chosen.</summary>
    public Action? ModelChanged
    {
        get => _model.Changed;
        set => _model.Changed = value;
    }

    /// <summary>List standalone image generators in the same model menu as chat models.</summary>
    public void IncludeImages(Views.ImageComposer images, Presentation.Design.DisplayPreferences preferences, Action<bool> select) =>
        _model.IncludeImages(images, preferences, select);

    /// <summary>Opens the model menu from its button.</summary>
    public void OpenModel() => _model.Open();

    /// <summary>Reads the model for the selected session, or for the next new session when none is open.</summary>
    public void RefreshModel() => _model.Refresh();

    /// <summary>Opens the access menu from its button.</summary>
    public void OpenAccess() => _access.Open();
}
