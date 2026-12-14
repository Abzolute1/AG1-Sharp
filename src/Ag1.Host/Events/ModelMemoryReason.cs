using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Working;

namespace Ag1.Host.Events;

/// <summary>
/// The one sentence on a model's working memory for the Settings page (2026-12-03): the sentence of the model's most recent session that
/// has sent a request and follows the model's setting (a session with its own setting says nothing of the model's); for a model with no
/// such session under Auto, where Auto starts its sessions and why; nothing otherwise.
/// </summary>
internal static class ModelMemoryReason
{
    /// <summary>The most sessions of a model looked at; the most recent come first.</summary>
    public const int MostSessions = 8;

    /// <summary>The sentence for <paramref name="profile"/> under <paramref name="mode"/>, or null.</summary>
    /// <param name="profile">The model.</param>
    /// <param name="mode">Its working-memory setting's word.</param>
    /// <param name="sessions">The sessions of the model, each with the sequence number of its last event.</param>
    /// <param name="followsModel">Whether a session follows the model's setting rather than its own.</param>
    /// <param name="read">What a session's last request held.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    public static async Task<string?> OfAsync(
        ProviderProfile profile,
        string mode,
        IEnumerable<(SessionId Session, long LastSeq)> sessions,
        Func<SessionId, bool> followsModel,
        Func<SessionId, CancellationToken, Task<ContextViewBody>> read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(read);
        foreach ((SessionId session, _) in sessions.OrderByDescending(static one => one.LastSeq).Take(MostSessions))
        {
            if (followsModel(session) && await read(session, cancellationToken).ConfigureAwait(false) is { Sent: true } view)
            {
                return view.Reason;
            }
        }

        if (!string.Equals(mode, WorkingSetting.AutoWord, StringComparison.Ordinal))
        {
            return null;
        }

        string where = profile.Local ? "a model on this PC" : profile.Private ? "a model on your own network" : "a cloud model";
        return ContextViewState.Starting(profile.ContextWindow, profile.SelfHosted, where);
    }
}
