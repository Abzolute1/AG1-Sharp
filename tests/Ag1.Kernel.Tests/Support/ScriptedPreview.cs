using Ag1.Domain.Ports;
using Ag1.Domain.Preview;

namespace Ag1.Kernel.Tests.Support;

/// <summary>A preview port whose answers a test scripts, remembering every order it was given (plan revision 167).</summary>
internal sealed class ScriptedPreview : IPreview
{
    private readonly Lock _gate = new();
    private readonly List<PreviewOrder> _orders = [];

    /// <summary>The answer to an order; by default the page's text, read from its own origin.</summary>
    public Func<PreviewOrder, PreviewAnswer> Answer { get; set; } = static _ => new PreviewAnswer("Hello", "http://127.0.0.1:50123", []);

    /// <summary>Every order, in order.</summary>
    public IReadOnlyList<PreviewOrder> Orders
    {
        get
        {
            lock (_gate)
            {
                return [.. _orders];
            }
        }
    }

    public Task<PreviewAnswer> RunAsync(PreviewOrder order, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _orders.Add(order);
        }

        return Task.FromResult(Answer(order));
    }

    /// <summary>The answer to a mockup; by default version 1 of it, shown at 960x600.</summary>
    public Func<MockupOrder, MockupShown> Mockup { get; set; } = static order => new MockupShown($"Showed mockup {order.Name} version 1.", 1, 960, 600, Shown: true, []);

    /// <summary>Every mockup, in order.</summary>
    public IReadOnlyList<MockupOrder> Mockups
    {
        get
        {
            lock (_gate)
            {
                return [.. _mockups];
            }
        }
    }

    private readonly List<MockupOrder> _mockups = [];

    public Task<MockupShown> ShowMockupAsync(MockupOrder order, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _mockups.Add(order);
        }

        return Task.FromResult(Mockup(order));
    }
}
