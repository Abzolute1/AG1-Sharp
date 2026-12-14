using Ag1.Domain.Ids;

namespace Ag1.Kernel;

/// <summary>
/// The options a session's next turn runs with, asked of the Host before each turn (audit 2026-12-02, P1 and P9): the model the
/// owner chose for the session, its effort, and the window its server reports. A change takes effect at the next turn and never
/// in the middle of one; the session's history is then compiled again under the new configuration key, as any change of key is.
/// </summary>
public interface ISessionConfiguration
{
    /// <summary>The options <paramref name="session"/>'s next turn runs with.</summary>
    ValueTask<KernelOptions> OptionsAsync(SessionId session, CancellationToken cancellationToken);
}
