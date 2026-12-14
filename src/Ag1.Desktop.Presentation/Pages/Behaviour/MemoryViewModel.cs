using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Models → Working memory (context pass 2B): for each model a session can use, how much of the conversation it keeps in view, as
/// <c>context.mode.read</c> holds it for that model: Auto (measured for the model, then adjusted as the session goes), Lean, Balanced or
/// Roomy, each with one line on its trade; an exact ceiling in tokens under Advanced. A choice is <c>context.mode.set</c> for the model
/// and saves at once; the Host applies it at a session's next message, and says every change as <c>context.mode.changed</c>. Each
/// model's line is the Host's own sentence of why its working memory stands where it does (<c>Reason</c>), read again after a change.
/// Then the project's instructions (2026-12-10): whether sessions give the model their folder's <c>AGENTS.md</c> or <c>CLAUDE.md</c>, as
/// <c>session.settings</c> holds it with no session, a switch saved at once and applied from each session's next message.
/// </summary>
public sealed partial class MemoryViewModel : SettingsPageModel
{
    public MemoryViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>The models, in the Host's order.</summary>
    public ObservableCollection<MemoryRow> Models { get; } = [];

    /// <summary>Whether sessions give the model the project's instructions from their folder, as the Host holds it.</summary>
    [ObservableProperty]
    public partial bool Instructions { get; private set; } = true;

    /// <summary>Whether the Host keeps the project's instructions switch; false for an older one, which hides it.</summary>
    [ObservableProperty]
    public partial bool HasInstructions { get; private set; }

    /// <summary>The line under the switch: what it does.</summary>
    public static string InstructionsLine => "Each message gives the model the AGENTS.md, or else CLAUDE.md, in the root of the session's folder: the project's own rules, such as how to build and test. It cannot widen what the model may do.";

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        ModelListBody listed = await RosterModel.ReadAsync(Calls, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<RosterModel> models = RosterModel.Of(listed);
        var read = new List<(RosterModel Model, ContextModeBody Mode)>();
        foreach (RosterModel model in models)
        {
            read.Add((model, await Calls.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody(model.Id), cancellationToken).ConfigureAwait(false)));
        }

        SessionSettingsBody? settings;
        try
        {
            settings = await Calls.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), cancellationToken).ConfigureAwait(false);
        }
        catch (HostCallException)
        {
            // An older Host has no such switch: the models are still shown.
            settings = null;
        }

        Ui.Post(() =>
        {
            if (settings is not null)
            {
                Take(settings);
            }

            Dictionary<string, MemoryRow> kept = Models.ToDictionary(static row => row.Id, StringComparer.Ordinal);
            Models.Clear();
            foreach ((RosterModel model, ContextModeBody mode) in read)
            {
                MemoryRow row = kept.TryGetValue(model.Id, out MemoryRow? shown) ? shown : new MemoryRow(model.Id, model.Name, BehaviourWords.Line(model.Where));
                row.Take(mode);
                Models.Add(row);
            }
        });
        return models.Count == 0;
    }

    /// <summary>Sets <paramref name="row"/>'s model to the mode <paramref name="mode"/> (auto, lean, balanced or roomy), at once.</summary>
    public Task<bool> ChooseAsync(MemoryRow row, string mode, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !CanChange || string.Equals(row.Mode, mode, StringComparison.Ordinal) || mode is MemoryWords.Fixed
            ? Task.FromResult(string.Equals(row.Mode, mode, StringComparison.Ordinal))
            : SetAsync(row, new ContextModeSetBody(mode, Profile: row.Id), cancellationToken);
    }

    /// <summary>
    /// Saves the Advanced field of <paramref name="row"/> as it holds it, as the field is left: a ceiling sets a fixed working memory;
    /// an emptied field takes a fixed one back to Auto; a ceiling out of bounds is said plainly and nothing is sent.
    /// </summary>
    public Task<bool> WriteCeilingAsync(MemoryRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!CanChange)
        {
            return Task.FromResult(false);
        }

        (int? ceiling, string? problem) = MemoryWords.ReadCeiling(row.CeilingText);
        if (problem is not null)
        {
            Note = problem;
            return Task.FromResult(false);
        }

        if (ceiling is null)
        {
            return row.IsFixed ? SetAsync(row, new ContextModeSetBody(MemoryWords.Auto, Profile: row.Id), cancellationToken) : Task.FromResult(true);
        }

        return row.IsFixed && row.Ceiling == ceiling
            ? Task.FromResult(true)
            : SetAsync(row, new ContextModeSetBody(MemoryWords.Fixed, ceiling, row.Id), cancellationToken);
    }

    /// <summary>Turns the project's instructions on or off for every session, from each one's next message.</summary>
    public Task<bool> SetInstructionsAsync(bool on, CancellationToken cancellationToken) =>
        !CanChange || !HasInstructions || on == Instructions
            ? Task.FromResult(on == Instructions)
            : SaveAsync(
                async () =>
                {
                    SessionSettingsBody now = await Calls.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Instructions: on), cancellationToken).ConfigureAwait(false);
                    Ui.Post(() => Take(now));
                },
                BehaviourWords.NextMessage);

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, AgentMethods.Changed, StringComparison.Ordinal)
            && IpcBody.Decode<SessionSettingsBody>(envelope.Body) is { SessionId: null } settings)
        {
            Ui.Post(() => Take(settings));
        }
        else if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, ContextMethods.ModeChanged, StringComparison.Ordinal))
        {
            ContextModeBody changed = IpcBody.Decode<ContextModeBody>(envelope.Body);
            if (changed.Profile is { } profile && changed.SessionId is null)
            {
                Ui.Post(() =>
                {
                    if (Models.FirstOrDefault(row => string.Equals(row.Id, profile, StringComparison.Ordinal)) is { } row)
                    {
                        row.Take(changed);
                        _ = ReasonAsync(row);
                    }
                });
            }
        }
    }

    /// <summary>Takes what the Host holds for every session: whether the project's instructions are given.</summary>
    private void Take(SessionSettingsBody settings)
    {
        HasInstructions = true;
        Instructions = settings.Instructions != false;
    }

    /// <summary>Reads <paramref name="row"/>'s model again for the Host's sentence of why, after a change; a refusal leaves the trade's line.</summary>
    private async Task ReasonAsync(MemoryRow row)
    {
        try
        {
            ContextModeBody read = await Calls.CallAsync<ContextModeReadBody, ContextModeBody>(ContextMethods.ModeRead, new ContextModeReadBody(row.Id), CancellationToken.None).ConfigureAwait(false);
            Ui.Post(() => row.TakeReason(read));
        }
        catch (HostCallException)
        {
            // The line on the mode's trade stands.
        }
    }

    private async Task<bool> SetAsync(MemoryRow row, ContextModeSetBody body, CancellationToken cancellationToken)
    {
        Ui.Post(() => row.IsBusy = true);
        try
        {
            return await SaveAsync(
                async () =>
                {
                    ContextModeBody now = await Calls.CallAsync<ContextModeSetBody, ContextModeBody>(ContextMethods.ModeSet, body, cancellationToken).ConfigureAwait(false);
                    Ui.Post(() => row.Take(now));
                    await ReasonAsync(row).ConfigureAwait(false);
                },
                BehaviourWords.NextMessage).ConfigureAwait(false);
        }
        finally
        {
            Ui.Post(() => row.IsBusy = false);
        }
    }
}
