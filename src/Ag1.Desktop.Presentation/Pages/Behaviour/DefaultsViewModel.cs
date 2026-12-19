using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Models → Defaults: the model new sessions start with, chosen from the models a session can use now (<c>model.list</c>), each with its
/// provider, where it runs and its reasoning levels; a choice is <c>model.set</c> for new sessions and saves at once. Then what new
/// sessions start with (2026-12-03), through <c>session.settings</c> with no session: the reasoning level per model (its <c>Levels</c>;
/// the model's own until the owner sets one), and Ultra for new sessions (<c>Ultra</c>, held as <c>DefaultUltra</c>), named only when a
/// model offers it. Each saves at once; sessions already open keep theirs; <c>session.settings.changed</c> is followed.
/// </summary>
public sealed partial class DefaultsViewModel : SettingsPageModel
{
    /// <summary>What the page says when no model is chosen.</summary>
    public const string NoneText = "Choose a default model for new chats. Existing chats keep their current model.";

    /// <summary>What the page says when no model is chosen and there is none to choose yet.</summary>
    public const string NoneYetText = "Add a provider key below or use a model on this PC.";

    /// <summary>What the page says when the background service was started with a fixed model.</summary>
    public const string FixedText = "The background service was started with a fixed model, so new sessions use it until it is restarted without that setting.";

    private SessionSettingsBody? _settings;

    public DefaultsViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>The models a new session can start with, in the Host's order.</summary>
    public ObservableCollection<DefaultModelRow> Models { get; } = [];

    /// <summary>Whether the list was read and no model is chosen for new sessions.</summary>
    [ObservableProperty]
    public partial bool HasNone { get; private set; }

    /// <summary>Whether the Host was started with a fixed model for new sessions (<c>AG1S_PROVIDER</c>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose), nameof(Locked))]
    public partial bool IsFixed { get; private set; }

    /// <summary>What is wrong with the owner's list of models, in the Host's words; empty when nothing is.</summary>
    [ObservableProperty]
    public partial string StoreProblem { get; private set; } = string.Empty;

    /// <summary>The level new sessions of the chosen model think at, such as "High"; empty when it has no levels to choose from.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReasoning))]
    public partial string Reasoning { get; private set; } = string.Empty;

    /// <summary>The levels the chosen model has, in words: "Low, Medium, High, Extra high and Max".</summary>
    [ObservableProperty]
    public partial string Levels { get; private set; } = string.Empty;

    /// <summary>Whether new sessions whose model offers Ultra start with it on, as the Host holds it.</summary>
    [ObservableProperty]
    public partial bool DefaultUltra { get; private set; }

    /// <summary>Whether a large goal started without plan first is offered plan first, as the Host holds it (2026-12-11); on until turned off.</summary>
    [ObservableProperty]
    public partial bool PlanOffer { get; private set; } = true;

    /// <summary>The line under the plan offer's switch: what it does.</summary>
    public static string PlanOfferLine => "When you start a large goal without planning, AG1 first asks whether to plan it: the model reads the specification and drafts steps you accept before anything changes.";

    /// <summary>Whether the Host keeps what new sessions start with (<c>session.settings</c>); false for an older one, which hides it.</summary>
    [ObservableProperty]
    public partial bool HasNewSessionSettings { get; private set; }

    /// <summary>Whether the reasoning row shows.</summary>
    public bool HasReasoning => Reasoning.Length > 0;

    /// <summary>The models whose level can be chosen, in the Host's order.</summary>
    public IReadOnlyList<DefaultModelRow> Leveled => [.. Models.Where(static row => row.HasLevels)];

    /// <summary>Whether the Ultra switch shows: a model a session can use offers it.</summary>
    public bool HasUltra => HasNewSessionSettings && Models.Any(static row => row.OffersUltra);

    /// <summary>The line under the Ultra switch: which models it applies to.</summary>
    public string UltraLine => "New sessions of " + BehaviourWords.List([.. Models.Where(static row => row.OffersUltra).Select(static row => row.Name)])
        + " start with Ultra on: several agents plan, build and check the work. Uses more of your model.";

    /// <summary>Whether a model can be chosen here: the owner's window, and no fixed model.</summary>
    public bool CanChoose => CanChange && !IsFixed;

    /// <summary>Why nothing can be chosen here; null when it can.</summary>
    public string? Locked => !CanChange ? BehaviourWords.NotOwner : IsFixed ? FixedText : null;

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        ModelListBody listed = await RosterModel.ReadAsync(Calls, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<RosterModel> models = RosterModel.Of(listed);
        SessionSettingsBody? settings;
        try
        {
            settings = await Calls.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), cancellationToken).ConfigureAwait(false);
        }
        catch (HostCallException)
        {
            // An older Host keeps no levels for new sessions: the models are still shown.
            settings = null;
        }

        Ui.Post(() =>
        {
            _settings = settings;
            Show(listed, models);
        });
        return models.Count == 0;
    }

    /// <summary>Makes <paramref name="row"/>'s model the one new sessions start with; sessions already open keep theirs.</summary>
    public Task<bool> ChooseAsync(DefaultModelRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChoose || row.IsChosen)
        {
            return Task.FromResult(row.IsChosen);
        }

        return SaveAsync(
            async () =>
            {
                ModelListBody listed = await Calls.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(row.Id), cancellationToken).ConfigureAwait(false);
                IReadOnlyList<RosterModel> models = RosterModel.Of(listed);
                Ui.Post(() => Show(listed, models));
            },
            "Saved. New sessions start with " + row.Name + ".");
    }

    /// <summary>
    /// Sets the level new sessions of <paramref name="row"/>'s model start at, by its place among the row's choices: 0 for the model's own,
    /// else one of its levels. Sessions already open keep theirs.
    /// </summary>
    public Task<bool> SetLevelAsync(DefaultModelRow row, int choice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange || choice < 0 || choice > row.Reasoning.Levels.Count || choice == row.LevelIndex)
        {
            return Task.FromResult(choice == row.LevelIndex);
        }

        string? level = choice == 0 ? null : row.Reasoning.Levels[choice - 1].Key;
        string words = level is null ? "the model's own level" : row.Reasoning.Levels[choice - 1].Label;
        var body = new SessionSettingsSetBody(Levels: new Dictionary<string, string?>(StringComparer.Ordinal) { [row.Id] = level });
        return SetAsync(body, "Saved. New sessions of " + row.Name + " start at " + words + ".", cancellationToken);
    }

    /// <summary>Turns Ultra for new sessions on or off; it applies to the models that offer it, and sessions already open keep theirs.</summary>
    public Task<bool> SetUltraAsync(bool on, CancellationToken cancellationToken) =>
        !CanChange || on == DefaultUltra
            ? Task.FromResult(on == DefaultUltra)
            : SetAsync(new SessionSettingsSetBody(Ultra: on), on ? "Saved. New sessions start with Ultra on where it is offered." : "Saved. New sessions start with Ultra off.", cancellationToken);

    /// <summary>Turns the offer to plan a large goal first on or off, for every session, from the next goal started.</summary>
    public Task<bool> SetPlanOfferAsync(bool on, CancellationToken cancellationToken) =>
        !CanChange || on == PlanOffer
            ? Task.FromResult(on == PlanOffer)
            : SetAsync(new SessionSettingsSetBody(PlanOffer: on), on ? "Saved. A large goal is first offered plan first." : "Saved. A goal starts as you give it.", cancellationToken);

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, AgentMethods.Changed, StringComparison.Ordinal)
            && IpcBody.Decode<SessionSettingsBody>(envelope.Body) is { SessionId: null } changed)
        {
            Ui.Post(() => Take(changed));
        }
    }

    private Task<bool> SetAsync(SessionSettingsSetBody body, string saved, CancellationToken cancellationToken) => SaveAsync(
        async () =>
        {
            SessionSettingsBody now = await Calls.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, body, cancellationToken).ConfigureAwait(false);
            Ui.Post(() => Take(now));
        },
        saved);

    /// <summary>Takes what the Host holds for new sessions: each model's level and the Ultra switch.</summary>
    private void Take(SessionSettingsBody settings)
    {
        _settings = settings;
        HasNewSessionSettings = true;
        DefaultUltra = settings.DefaultUltra == true;
        PlanOffer = settings.PlanOffer != false;
        foreach (DefaultModelRow row in Models)
        {
            row.Level = settings.Levels?.GetValueOrDefault(row.Id);
        }

        OnPropertyChanged(nameof(Leveled));
    }

    private void Show(ModelListBody listed, IReadOnlyList<RosterModel> models)
    {
        Models.Clear();
        foreach (RosterModel model in models)
        {
            string[] parts = [.. model.Where, DefaultModelRow.LevelsWords(model.Choice.Reasoning), model.Choice.Available ? string.Empty : "not available now: its provider has no key"];
            Models.Add(new DefaultModelRow(model.Id, model.Name, BehaviourWords.Line(parts), model.Choice.Reasoning, model.Choice.Ultra) { IsChosen = string.Equals(model.Id, listed.Default, StringComparison.Ordinal) });
        }

        HasNone = listed.Default is null;
        IsFixed = listed.Fixed == true;
        StoreProblem = listed.Problem ?? string.Empty;
        if (_settings is { } settings)
        {
            Take(settings);
        }

        ReasoningLevels levels = Models.FirstOrDefault(static row => row.IsChosen)?.Reasoning ?? ReasoningLevels.None;
        Reasoning = levels.Kind == ReasoningKind.None || listed.Effort is null ? string.Empty : levels.Label(listed.Effort);
        Levels = BehaviourWords.List([.. levels.Levels.Select(static level => level.Label)]);
    }
}
