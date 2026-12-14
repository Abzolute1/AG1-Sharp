using System.Globalization;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Models → Agents (parallel subagents of 2026-12-03): how many agents may work at the same time in a new session, 1 to 16
/// (<c>session.settings</c> and <c>session.settings.set</c> for new sessions), saved at once; and Ultra in one line, named only for the
/// models whose information says they offer it (<c>model.list</c>'s <c>ultra</c>). Ultra is turned on for one session in the model
/// menu, or for new sessions in Defaults, so this page explains it and names where it is offered.
/// </summary>
public sealed partial class AgentsViewModel : SettingsPageModel
{
    /// <summary>Ultra, in one line.</summary>
    public const string UltraLine = "Several agents plan, build and check the work. Uses more of your model.";

    public AgentsViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>The choices of the limit: 1 to 16.</summary>
    public static IReadOnlyList<int> Limits { get; } = [.. Enumerable.Range(AgentMethods.MinAgents, AgentMethods.MaxAgents - AgentMethods.MinAgents + 1)];

    /// <summary>How many agents may work at the same time in a new session, as the Host holds it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LimitWords))]
    public partial int Agents { get; private set; } = AgentMethods.DefaultAgents;

    /// <summary>The models a session can use now that offer Ultra, by name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UltraWords), nameof(HasUltra))]
    public partial IReadOnlyList<string> UltraModels { get; private set; } = [];

    /// <summary>The models that offer Ultra once their provider's key is added, by name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UltraWords))]
    public partial IReadOnlyList<string> UltraLater { get; private set; } = [];

    /// <summary>Whether any model a session can use now offers Ultra.</summary>
    public bool HasUltra => UltraModels.Count > 0;

    /// <summary>The limit in words, for a screen reader and the note.</summary>
    public string LimitWords => Agents == 1 ? "one agent at a time" : "up to " + Agents.ToString(CultureInfo.InvariantCulture) + " agents at the same time";

    /// <summary>Which models offer Ultra, or plainly that none does.</summary>
    public string UltraWords => (UltraModels.Count, UltraLater.Count) switch
    {
        ( > 0, _) => "Offered for " + BehaviourWords.List(UltraModels) + ". Turn it on for one session in the model menu, or for new sessions in Defaults.",
        (0, > 0) => "None of the models you can use now offers Ultra. " + BehaviourWords.List(UltraLater) + (UltraLater.Count == 1 ? " offers" : " offer") + " it once its provider's key is added in Providers.",
        _ => "None of your models offers Ultra. It needs a cloud model that uses tools and has the extra high reasoning level.",
    };

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        SessionSettingsBody settings = await Calls.CallAsync<SessionSettingsReadBody, SessionSettingsBody>(AgentMethods.Read, new SessionSettingsReadBody(), cancellationToken).ConfigureAwait(false);
        ModelListBody listed = await RosterModel.ReadAsync(Calls, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ModelInfoBody> ultra = [.. (listed.Models ?? []).Where(static model => model.Ultra == true && !string.Equals(model.Support, ProviderWords.Planned, StringComparison.Ordinal))];
        Ui.Post(() =>
        {
            Agents = settings.DefaultAgents;
            UltraModels = [.. ultra.Where(static model => model.Available).Select(static model => model.DisplayName).Distinct(StringComparer.Ordinal)];
            UltraLater = [.. ultra.Where(static model => !model.Available).Select(static model => model.DisplayName).Distinct(StringComparer.Ordinal)];
        });
        return false;
    }

    /// <summary>Sets how many agents may work at the same time in a new session; sessions already open keep theirs.</summary>
    public Task<bool> SetAgentsAsync(int agents, CancellationToken cancellationToken)
    {
        if (!CanChange || agents == Agents)
        {
            return Task.FromResult(agents == Agents);
        }

        string words = agents == 1 ? "one agent at a time" : "up to " + agents.ToString(CultureInfo.InvariantCulture) + " agents at the same time";
        return SaveAsync(
            async () =>
            {
                SessionSettingsBody now = await Calls.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(Agents: agents), cancellationToken).ConfigureAwait(false);
                Ui.Post(() => Agents = now.DefaultAgents);
            },
            "Saved. New sessions run " + words + ".");
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (envelope.Kind == EnvelopeKind.Event && string.Equals(envelope.Method, AgentMethods.Changed, StringComparison.Ordinal))
        {
            SessionSettingsBody changed = IpcBody.Decode<SessionSettingsBody>(envelope.Body);
            Ui.Post(() => Agents = changed.DefaultAgents);
        }
    }
}
