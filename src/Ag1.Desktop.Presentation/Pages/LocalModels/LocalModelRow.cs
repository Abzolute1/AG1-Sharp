using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One model of the library (LocalModels-v11): its name and quantisation, its fit in words, its size at the right; opened in
/// place, its main settings in two columns, every other under "All settings", and Reset and Forget. Its file is never touched here.
/// </summary>
public sealed partial class LocalModelRow : ObservableObject
{
    /// <summary>The settings shown before "All settings": the board's four, the backend being the fourth.</summary>
    public static IReadOnlyList<string> MainKeys { get; } = ["contextLength", "gpuLayers", "threads"];

    public LocalModelRow(LocalModelBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
    }

    /// <summary>What the Host said of it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Quantisation), nameof(Size), nameof(FitWords), nameof(Tone), nameof(AccessibleName), nameof(HasProblem))]
    public partial LocalModelBody Body { get; set; }

    /// <summary>Whether its settings are open in place.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether every setting shows, not only the main ones.</summary>
    [ObservableProperty]
    public partial bool ShowsAll { get; set; }

    /// <summary>Whether its settings are being read or written.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Whether the local server starts with it (D-P8-97): the model chosen when it can run here, else the first that can.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(StartWords))]
    public partial bool Starts { get; set; }

    /// <summary>Whether the owner chose it to start the server with, though it cannot start now; another starts instead.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName), nameof(StartWords))]
    public partial bool ChosenButHeld { get; set; }

    /// <summary>What its line says of the start after its fit: <see cref="StartsWords"/>, <see cref="HeldWords"/>, or nothing.</summary>
    public string StartWords => Starts ? StartsWords : ChosenButHeld ? HeldWords : string.Empty;

    /// <summary>The line's words for the model the local server starts with.</summary>
    public const string StartsWords = "Starts with the local server";

    /// <summary>The line's words for the model chosen to start that cannot start now.</summary>
    public const string HeldWords = "Chosen to start, but cannot now";

    /// <summary>Whether "Forget this model" waits for its confirmation.</summary>
    [ObservableProperty]
    public partial bool IsForgetting { get; set; }

    /// <summary>The fit with its own settings, once they were read; the suggestion's otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FitWords), nameof(Tone))]
    public partial FitBody? OwnFit { get; set; }

    /// <summary>The backend pinned to it; null for the default.</summary>
    [ObservableProperty]
    public partial string? BackendId { get; set; }

    /// <summary>The exact command line its settings give, for "All settings".</summary>
    [ObservableProperty]
    public partial string CommandLine { get; set; } = string.Empty;

    /// <summary>The main settings, read when it opens.</summary>
    public ObservableCollection<LocalSettingRow> Main { get; } = [];

    /// <summary>Every other setting, not advanced.</summary>
    public ObservableCollection<LocalSettingRow> More { get; } = [];

    /// <summary>The advanced settings.</summary>
    public ObservableCollection<LocalSettingRow> Advanced { get; } = [];

    /// <summary>Its id.</summary>
    public string Id => Body.Id;

    /// <summary>Its name, without the quantisation.</summary>
    public string Name => Body.Name;

    /// <summary>Its quantisation, in the quiet colour after the name; empty when unknown.</summary>
    public string Quantisation => Body.Quantisation ?? string.Empty;

    /// <summary>Its size on disk.</summary>
    public string Size => Measures.Size(Body.Bytes);

    /// <summary>Its fit in words, or why it cannot be used.</summary>
    public string FitWords => Body.Problem ?? (OwnFit ?? Body.Fit)?.Words ?? "Whether it fits this PC is not known: its file says too little.";

    /// <summary>How its fit reads: a missing or unusable file, or a model too large for the graphics card, is a problem.</summary>
    public StateTone Tone => Body.Problem is null ? StateTones.Of((OwnFit ?? Body.Fit)?.Verdict) : StateTone.Problem;

    /// <summary>Whether its file is missing or cannot be used.</summary>
    public bool HasProblem => Body.Problem is not null;

    /// <summary>The automation id of its row; its controls add <c>.reset</c>, <c>.forget</c>, <c>.all</c>.</summary>
    public string AutomationId => "localmodels.model." + Body.Id;

    /// <summary>What a screen reader says of it.</summary>
    public string AccessibleName => string.Join(", ", new[] { Body.Name, Quantisation, FitWords, Starts ? "starts with the local server" : ChosenButHeld ? "chosen to start, but cannot now" : string.Empty, Size, IsOpen ? "settings open" : "settings closed" }.Where(static part => part.Length > 0));

    /// <summary>Takes the Host's settings: the main ones, the rest, the advanced ones, its fit and its backend.</summary>
    public void Take(LocalSettingsBody settings) => Take(settings, static _ => false);

    private void Take(LocalSettingsBody settings, Func<LocalSettingRow, bool> keepDraft)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Fill(Main, settings.Settings.Where(static setting => MainKeys.Contains(setting.Key, StringComparer.Ordinal)).OrderBy(static setting => IndexOf(setting.Key)), keepDraft);
        Fill(More, settings.Settings.Where(static setting => !setting.Advanced && !MainKeys.Contains(setting.Key, StringComparer.Ordinal)), keepDraft);
        Fill(Advanced, settings.Settings.Where(static setting => setting.Advanced), keepDraft);
        OwnFit = settings.Fit;
        BackendId = settings.BackendId;
        CommandLine = settings.CommandLine;
    }

    private static int IndexOf(string key) => MainKeys.Select((main, index) => (main, index)).First(pair => string.Equals(pair.main, key, StringComparison.Ordinal)).index;

    private void Fill(ObservableCollection<LocalSettingRow> rows, IEnumerable<SettingBody> settings, Func<LocalSettingRow, bool> keepDraft)
    {
        SettingBody[] given = [.. settings];
        if (rows.Count == given.Length && rows.Select(static row => row.Key).SequenceEqual(given.Select(static setting => setting.Key), StringComparer.Ordinal))
        {
            // The same settings: each row takes its new value in place, so a field being typed in is not rebuilt under the pointer.
            for (int index = 0; index < given.Length; index++)
            {
                rows[index].Take(given[index], keepDraft(rows[index]));
            }

            return;
        }

        rows.Clear();
        foreach (SettingBody setting in given)
        {
            rows.Add(new LocalSettingRow(setting, Body.TrainedContext));
        }
    }

    private Task _tail = Task.CompletedTask;

    // Called on the UI thread. Serialize edits per model and preserve typing that postdates each request.
    internal async Task<bool> ApplyAsync(IUiDispatcher ui, Func<Task<LocalSettingsBody>> call, Action<string> note, string? saved, string? field, bool reset = false)
    {
        Task previous = _tail;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _tail = done.Task;
        IsBusy = true;
        var submitted = Main.Concat(More).Concat(Advanced)
            .Where(row => reset || string.Equals(row.Key, field, StringComparison.Ordinal))
            .ToDictionary(static row => row, static row => row.Text);
        try
        {
            await previous.ConfigureAwait(false);
            LocalSettingsBody settings = await call().ConfigureAwait(false);
            ui.Post(() =>
            {
                Take(settings, row => submitted.TryGetValue(row, out string? text)
                    ? !string.Equals(text, row.Text, StringComparison.Ordinal)
                    : row.Edited);
                if (saved is not null)
                {
                    note(saved);
                }
            });
            return true;
        }
        catch (HostCallException refused)
        {
            ui.Post(() => note(SettingsPageModel.Plain(refused)));
            return false;
        }
        finally
        {
            ui.Post(() =>
            {
                if (ReferenceEquals(_tail, done.Task))
                {
                    IsBusy = false;
                }
            });
            done.TrySetResult();
        }
    }
}
