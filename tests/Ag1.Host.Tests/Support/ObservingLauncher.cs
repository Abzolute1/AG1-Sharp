using Ag1.Domain.Containment;
using Ag1.Domain.Ports;

namespace Ag1.Host.Tests.Support;

/// <summary>
/// A launcher on the way to the Host's own (plan revision 111, design notes C10): it runs <c>before</c> each launch,
/// for example to change the executable after the Host checked it, and keeps every request and the receipt of every process.
/// </summary>
internal sealed class ObservingLauncher(IContainmentLauncher inner, Func<LaunchRequest, Task>? before = null) : IContainmentLauncher
{
    private readonly List<LaunchRequest> _requests = [];
    private readonly List<LaunchReceipt> _receipts = [];

    /// <summary>Every request, in order.</summary>
    public IReadOnlyList<LaunchRequest> Requests => _requests;

    /// <summary>The receipt of every process launched, in order.</summary>
    public IReadOnlyList<LaunchReceipt> Receipts => _receipts;

    /// <inheritdoc/>
    public async ValueTask<IContainedProcess> LaunchAsync(LaunchRequest request, CancellationToken cancellationToken)
    {
        _requests.Add(request);
        if (before is not null)
        {
            await before(request).ConfigureAwait(false);
        }

        IContainedProcess process = await inner.LaunchAsync(request, cancellationToken).ConfigureAwait(false);
        _receipts.Add(process.Receipt);
        return process;
    }
}
