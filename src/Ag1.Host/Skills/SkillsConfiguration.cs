using Ag1.Domain.Ids;
using Ag1.Kernel;

namespace Ag1.Host.Skills;

/// <summary>
/// The options of a session's next turn with the skills served as the turn starts (skills of 2026-12-10): asked before each turn, so a
/// skill enabled, disabled or changed takes effect at the next turn and never in the middle of one.
/// </summary>
/// <param name="inner">The options before the skills.</param>
/// <param name="source">Where the skills come from; null for a Host without them, whose sessions are given none.</param>
internal sealed class SkillsConfiguration(ISessionConfiguration inner, SkillShelfSource? source) : ISessionConfiguration
{
    /// <inheritdoc />
    public async ValueTask<KernelOptions> OptionsAsync(SessionId session, CancellationToken cancellationToken) =>
        With(await inner.OptionsAsync(session, cancellationToken).ConfigureAwait(false), source, session);

    /// <summary>
    /// <paramref name="options"/> with the skills <paramref name="source"/> serves <paramref name="session"/>, of <paramref name="workspace"/>
    /// when it is known, now; as they are without a source.
    /// </summary>
    public static KernelOptions With(KernelOptions options, SkillShelfSource? source, SessionId session, string? workspace = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        return source is null ? options : options with { Skills = source.For(session, workspace).Shelf() };
    }
}
