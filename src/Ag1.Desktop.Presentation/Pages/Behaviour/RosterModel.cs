using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One model a session can use, as Models → Defaults and Working memory list it: the Host's profile, what the Host states of its model
/// (absent from an older Host), and its name and reasoning as the model menu shows them.
/// </summary>
/// <param name="Profile">The profile, as <c>model.list</c> gives it.</param>
/// <param name="Info">What the Host states of its model; null from a Host before the provider setup.</param>
/// <param name="Choice">Its name, provider and reasoning levels, as the model menu shows them.</param>
public sealed record RosterModel(ModelProfileBody Profile, ModelInfoBody? Info, ModelChoice Choice)
{
    /// <summary>The profile's id.</summary>
    public string Id => Profile.Id;

    /// <summary>The model's name.</summary>
    public string Name => Choice.Name;

    /// <summary>Where it runs, in the parts of a row's line.</summary>
    public IReadOnlyList<string> Where => BehaviourWords.Where(Profile, Choice.Provider);

    /// <summary>The models of <paramref name="listed"/> a new session can use now, in the Host's order; the default always among them.</summary>
    public static IReadOnlyList<RosterModel> Of(ModelListBody listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        return
        [
            .. listed.Profiles
                .Select(profile =>
                {
                    ModelInfoBody? info = listed.Models?.FirstOrDefault(model => string.Equals(model.Id, profile.Id, StringComparison.Ordinal));
                    return new RosterModel(profile, info, ModelChoice.Of(profile, string.Equals(profile.Id, listed.Default, StringComparison.Ordinal), info));
                })
                .Where(static model => model.Choice.Available || model.Choice.InUse),
        ];
    }

    /// <summary>What <c>model.list</c> says for new sessions.</summary>
    public static Task<ModelListBody> ReadAsync(ISettingsCalls calls, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(calls);
        return calls.CallAsync<ModelListRequestBody, ModelListBody>(UiMethods.ModelList, new ModelListRequestBody(), cancellationToken);
    }
}
