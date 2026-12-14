using System.Net;
using System.Net.Sockets;
using Ag1.Host.Egress;

namespace Ag1.Host.Tests.Egress.Support;

/// <summary>
/// A resolver that answers what the test says (design spec §7.6, "Test seam"). Each name has a queue of
/// answers; a name asked about again gets the next one, so that a test can make a name answer differently the
/// second time and show that the Host never asks twice.
/// </summary>
internal sealed class ScriptedResolver : IEgressResolver
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Queue<IReadOnlyList<IPAddress>>> _answers = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _asked = [];

    /// <summary>Every name asked about, in order.</summary>
    public IReadOnlyList<string> Asked
    {
        get
        {
            lock (_gate)
            {
                return [.. _asked];
            }
        }
    }

    /// <summary>Adds the next answer for <paramref name="host"/>.</summary>
    public ScriptedResolver Answer(string host, params string[] addresses)
    {
        lock (_gate)
        {
            if (!_answers.TryGetValue(host, out Queue<IReadOnlyList<IPAddress>>? queue))
            {
                _answers[host] = queue = new Queue<IReadOnlyList<IPAddress>>();
            }

            queue.Enqueue([.. addresses.Select(IPAddress.Parse)]);
        }

        return this;
    }

    public Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _asked.Add(host);
            return _answers.TryGetValue(host, out Queue<IReadOnlyList<IPAddress>>? queue) && queue.TryDequeue(out IReadOnlyList<IPAddress>? next)
                ? Task.FromResult(next)
                : throw new SocketException((int)SocketError.HostNotFound);
        }
    }
}
