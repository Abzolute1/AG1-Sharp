using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Settings → Models, fleshed out like Cursor's (2026-12-03): every model a session can use (<c>model.list</c>), grouped by provider in
/// the Host's order, each with a switch for "show in the model menu" (<c>model.show</c>, the owner's), found by the words typed in its
/// search. The model menu lists exactly the models switched on, and the one in use. What is shown is always the Host's answer.
/// </summary>
public sealed partial class ModelMenuViewModel : SettingsPageModel
{
    public ModelMenuViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>The models, in the Host's order.</summary>
    public ObservableCollection<ModelMenuRow> Rows { get; } = [];

    /// <summary>The words typed in the search; every one must be found in a model's name, provider or line.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Groups))]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>The models the search finds, grouped by provider in the Host's order; every model when nothing is typed.</summary>
    public IReadOnlyList<(string ProviderId, string Provider, IReadOnlyList<ModelMenuRow> Rows)> Groups
    {
        get
        {
            string[] words = Query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return
            [
                .. Rows.Where(row => row.Matches(words))
                    .GroupBy(static row => row.ProviderId, StringComparer.Ordinal)
                    .Select(static group => (group.Key, group.First().Provider, (IReadOnlyList<ModelMenuRow>)[.. group])),
            ];
        }
    }

    /// <summary>How many models the menu shows now.</summary>
    public int ShownCount => Rows.Count(static row => row.Shown || row.InUse);

    /// <summary>
    /// Shows <paramref name="row"/> in the model menu or takes it out (<c>model.show</c>), then shows what the Host answered; true when it
    /// was kept. The model in use stays in the menu whatever its switch says.
    /// </summary>
    public async Task<bool> ShowInMenuAsync(ModelMenuRow row, bool shown, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return await SaveAsync(
            async () =>
            {
                ModelListBody listed = await Calls.CallAsync<ModelShowBody, ModelListBody>(UiMethods.ModelShow, new ModelShowBody(row.Id, shown), cancellationToken).ConfigureAwait(false);
                Ui.Post(() => Show(listed));
            },
            shown ? row.Name + " is in the model menu" : row.Name + " is no longer in the model menu").ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        ModelListBody listed = await Calls.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(), cancellationToken).ConfigureAwait(false);
        Ui.Post(() => Show(listed));
        return !ModelChoices.Of(listed).Profiles.Any();
    }

    /// <summary>Shows what <c>model.list</c> gave: the models a session can use, each switch as the Host holds it.</summary>
    public void Show(ModelListBody listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Rows.Clear();
        foreach (ModelChoice choice in ModelChoices.Of(listed).Profiles)
        {
            ModelInfoBody? info = listed.Models?.FirstOrDefault(model => string.Equals(model.Id, choice.Id, StringComparison.Ordinal));
            string providerId = choice.Local ? "local" : info?.Provider ?? choice.Provider;
            string provider = choice.Local ? "On this PC" : choice.Provider;
            Rows.Add(new ModelMenuRow(choice.Id, choice.Name, providerId, provider, Line(choice, info), choice.InUse, choice.Shown));
        }

        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(ShownCount));
    }

    /// <summary>"Reasoning from Low to Max · 200,000 tokens of context · new sessions use it"; where it runs first when its group does not say.</summary>
    private static string Line(ModelChoice choice, ModelInfoBody? info)
    {
        var parts = new List<string>();
        if (!string.Equals(choice.Detail, choice.Provider, StringComparison.OrdinalIgnoreCase))
        {
            parts.Add(choice.Detail);
        }

        if (choice.Reasoning.Kind == ReasoningKind.Levels && choice.Reasoning.Levels.Count > 1)
        {
            parts.Add("reasoning from " + choice.Reasoning.Levels[0].Label + " to " + choice.Reasoning.Levels[^1].Label);
        }

        if (info?.ContextWindow is { } window)
        {
            parts.Add(window.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " tokens of context");
        }

        if (choice.InUse)
        {
            parts.Add("new sessions use it");
        }

        string line = string.Join(" · ", parts.Where(static part => part.Length > 0));
        return line.Length > 0 ? char.ToUpperInvariant(line[0]) + line[1..] : line;
    }
}
