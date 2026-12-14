using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Kernel.Tests.Support;

/// <summary>
/// A model for parallel subagents (parallel subagents of 2026-12-03): each conversation is told apart by a marker in its user
/// messages, the longest that matches, and answered from its own script, so a test does not depend on the order in which children ask. A step may wait before it
/// answers; while it waits its request counts as in flight, which a test reads to see what ran at the same time.
/// </summary>
internal sealed class RoutedModel : IModelProvider<ModelRequest, ModelEvent>
{
    private readonly Lock _gate = new();
    private readonly List<(string Marker, Func<ModelRequest, CancellationToken, Task<IReadOnlyList<ModelEvent>>>[] Steps)> _routes = [];
    private readonly Dictionary<string, int> _asked = new(StringComparer.Ordinal);
    private readonly List<string> _order = [];
    private readonly List<ModelRequest> _requests = [];
    private int _inFlight;

    /// <summary>The most requests that were in flight at once.</summary>
    public int MostInFlight { get; private set; }

    /// <summary>The requests in flight now.</summary>
    public int InFlight
    {
        get
        {
            lock (_gate)
            {
                return _inFlight;
            }
        }
    }

    /// <summary>The marker of each request, in the order the requests arrived.</summary>
    public IReadOnlyList<string> Order
    {
        get
        {
            lock (_gate)
            {
                return [.. _order];
            }
        }
    }

    /// <summary>Every request, in order.</summary>
    public IReadOnlyList<ModelRequest> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    /// <summary>The requests of the conversation marked <paramref name="marker"/>, in order.</summary>
    public IReadOnlyList<ModelRequest> Of(string marker)
    {
        lock (_gate)
        {
            return [.. _requests.Where((_, index) => string.Equals(_order[index], marker, StringComparison.Ordinal))];
        }
    }

    /// <summary>The conversation whose first user message holds <paramref name="marker"/> is answered by <paramref name="steps"/>, in turn.</summary>
    public RoutedModel Route(string marker, params Func<ModelRequest, IReadOnlyList<ModelEvent>>[] steps)
    {
        _routes.Add((marker, [.. steps.Select(static step => (Func<ModelRequest, CancellationToken, Task<IReadOnlyList<ModelEvent>>>)((request, _) => Task.FromResult(step(request))))]));
        return this;
    }

    /// <summary>As <see cref="Route(string, Func{ModelRequest, IReadOnlyList{ModelEvent}}[])"/>, with steps that may wait before they answer.</summary>
    public RoutedModel RouteAsync(string marker, params Func<ModelRequest, CancellationToken, Task<IReadOnlyList<ModelEvent>>>[] steps)
    {
        _routes.Add((marker, steps));
        return this;
    }

    public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string first = string.Join("\n", request.Messages.OfType<UserMessage>().Select(static message => message.Text));
        Func<ModelRequest, CancellationToken, Task<IReadOnlyList<ModelEvent>>> step;
        lock (_gate)
        {
            // The longest marker that matches wins, so that a child's marker is never taken for its parent's.
            (string marker, Func<ModelRequest, CancellationToken, Task<IReadOnlyList<ModelEvent>>>[] steps) = _routes
                .Where(route => first.Contains(route.Marker, StringComparison.Ordinal))
                .OrderByDescending(static route => route.Marker.Length)
                .First();
            int number = _asked.GetValueOrDefault(marker);
            _asked[marker] = number + 1;
            _order.Add(marker);
            _requests.Add(request);
            step = number < steps.Length ? steps[number] : static (_, _) => Task.FromResult(Ag1.Testing.Models.ModelScript.Say("Nothing more."));
            _inFlight++;
            MostInFlight = Math.Max(MostInFlight, _inFlight);
        }

        IReadOnlyList<ModelEvent> events;
        try
        {
            events = await step(request, cancellationToken);
        }
        finally
        {
            lock (_gate)
            {
                _inFlight--;
            }
        }

        foreach (ModelEvent modelEvent in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return modelEvent;
        }
    }
}
