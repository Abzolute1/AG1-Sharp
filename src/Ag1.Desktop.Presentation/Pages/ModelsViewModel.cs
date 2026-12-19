using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The Models page (P6.4 contract 3; plan revision 86, design notes C31): the provider profiles as
/// <c>model.list</c> gives them and the one in use. Choosing one is <c>model.set</c> (audit 2026-12-02, P1): for a session it takes
/// effect at the session's next turn, and for new sessions at once, without a restart. The keys the profiles need are its
/// <see cref="Secrets"/> (C35).
/// </summary>
public sealed partial class ModelsViewModel : ObservableObject
{
    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;

    public ModelsViewModel(HostConnection connection, IUiDispatcher ui)
    {
        _connection = connection;
        _ui = ui;
        Secrets = new SecretsViewModel(connection, ui);
        Providers = new ProvidersViewModel(new HostProviderDirectory(connection), ui);
    }

    /// <summary>The providers of the Models section, over today's Host (v11, stage D).</summary>
    public ProvidersViewModel Providers { get; }

    /// <summary>The profiles that run on this PC, for the section's "On this PC".</summary>
    public IEnumerable<ModelCard> Local => Profiles.Where(static card => card.Profile.Local);

    /// <summary>The Secrets page: the keys the profiles need, set or not.</summary>
    public SecretsViewModel Secrets { get; }

    /// <summary>How the profile in use is chosen, stated once.</summary>
    public static string Explanation =>
        "Choose the model new sessions use, or switch a session's model; a session takes it from its next turn on, without a restart.";

    /// <summary>What the page says when no model is chosen.</summary>
    public static string NoneText => "Choose a default model for new chats. Existing chats keep their current model.";

    /// <summary>The profiles, in the Host's order.</summary>
    public ObservableCollection<ModelCard> Profiles { get; } = [];

    /// <summary>Whether the list has been read and no profile is in use.</summary>
    [ObservableProperty]
    public partial bool HasNone { get; private set; }

    /// <summary>Reads the profiles from the Host, and whether their keys are set.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        ModelListBody listed = await _connection.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(), cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Show(listed));
        await Secrets.LoadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// What <c>model.list</c> says for <paramref name="session"/>, or for new sessions when it is null (P1), without changing what
    /// the page shows: the composer's model picker reads the session it is shown for.
    /// </summary>
    public Task<ModelListBody> ReadAsync(Domain.Ids.SessionId? session, CancellationToken cancellationToken) =>
        _connection.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(session), cancellationToken);

    /// <summary>Whether this connection may choose a model: <c>model.set</c> is the owner's (P1).</summary>
    public bool CanChoose => _connection.IsOwner;

    /// <summary>
    /// The model of <paramref name="session"/> from its next turn on, or of new sessions when it is null, and its effort (audit
    /// 2026-12-02, P1 and P11): <c>model.set</c>, owner only. The page then shows what the Host answered. A model picker calls this
    /// with the session it is shown for; <c>model.list</c> with that session gives what it shows.
    /// </summary>
    /// <param name="profile">The profile's id; null to let the session follow new sessions' model.</param>
    /// <param name="session">The session; null for new sessions.</param>
    /// <param name="effort">One of <see cref="Contracts.Model.ModelEffortWords.All"/> for a session; null for the profile's own.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    public async Task<ModelListBody> UseAsync(string? profile, Domain.Ids.SessionId? session, string? effort, CancellationToken cancellationToken)
    {
        ModelListBody listed;
        if (session is null && profile is not null && effort is not null)
        {
            var settings = new SessionSettingsSetBody(Levels: new Dictionary<string, string?>(StringComparer.Ordinal) { [profile] = effort });
            _ = await _connection.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, settings, cancellationToken).ConfigureAwait(false);
            listed = await ReadAsync(null, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            listed = await _connection.CallAsync<ModelSetBody, ModelListBody>(UiMethods.ModelSet, new ModelSetBody(profile, session, effort), cancellationToken).ConfigureAwait(false);
        }

        if (session is null)
        {
            _ui.Post(() => Show(listed));
        }

        return listed;
    }

    /// <summary>Shows what <c>model.list</c> gave.</summary>
    public void Show(ModelListBody listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Profiles.Clear();
        foreach (ModelProfileBody profile in listed.Profiles)
        {
            Profiles.Add(new ModelCard(profile, string.Equals(profile.Id, listed.InUse, StringComparison.Ordinal)));
        }

        HasNone = listed.InUse is null;
    }
}
