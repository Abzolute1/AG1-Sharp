using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// The first screen (the owner's "open the app, type, get an answer", 2026-12-03), from one call, <c>host.status {setup: true}</c>: with no
/// model a session could use and no session yet, one calm screen with two ways to get one (a provider's key, or a model on this PC); a
/// person who already has sessions is never shown it, they open their chat and pick a model in the composer; with a model, the start
/// (<see cref="ChatStart"/>), where the first send makes the chat. A Host that does not say (an older one, or a connection that is not
/// the owner's) changes nothing: the window opens as it always did.
/// </summary>
public static class FirstRun
{
    /// <summary>
    /// What the window does first, from what the Host says of its setup and how many sessions it lists: with a model a session could use,
    /// the start (2026-12-12), sessions or not.
    /// </summary>
    public static FirstRunStep Of(HostSetupBody? setup, int sessions) => setup switch
    {
        null => FirstRunStep.Nothing,
        { ModelReady: false, ModelsAvailable: 0 } => sessions == 0 ? FirstRunStep.Choices : FirstRunStep.Nothing,
        _ => FirstRunStep.Start,
    };

    /// <summary>Asks the Host what a first screen needs; null when it does not say.</summary>
    public static async Task<HostSetupBody?> SetupAsync(HostConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        try
        {
            HostStatusBody status = await connection.CallAsync<HostStatusRequestBody, HostStatusBody>(UiMethods.HostStatus, new HostStatusRequestBody(Setup: true), cancellationToken).ConfigureAwait(false);
            return status.Setup;
        }
        catch (HostCallException)
        {
            return null;
        }
    }

    /// <summary>The first Settings page of <paramref name="candidates"/> that Settings has; the models page otherwise.</summary>
    public static string PageOf(params string[] candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        return candidates.FirstOrDefault(static page => Pages.SettingsSection.Of(page) is not null) ?? "models";
    }
}
