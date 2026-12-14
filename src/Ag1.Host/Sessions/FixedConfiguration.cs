using Ag1.Domain.Ids;
using Ag1.Kernel;

namespace Ag1.Host.Sessions;

/// <summary>The options a session was opened with, for a Host composed without models, whose sessions keep them.</summary>
/// <param name="options">The options.</param>
internal sealed class FixedConfiguration(KernelOptions options) : ISessionConfiguration
{
    /// <inheritdoc />
    public ValueTask<KernelOptions> OptionsAsync(SessionId session, CancellationToken cancellationToken) => ValueTask.FromResult(options);
}
