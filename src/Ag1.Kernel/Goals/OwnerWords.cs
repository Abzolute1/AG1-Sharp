namespace Ag1.Kernel.Goals;

/// <summary>
/// The owner's messages to a goal whose turns the harness is carrying on (2026-12-11, <c>goal.say</c>): held in memory only, in the order
/// they were given, each the start of the goal's next turn as the owner's words. A message is given to the model when the turn that carries
/// it has started; it is withdrawn when its sender goes away first, and discarded with a refusal when the chain of turns ends first. Nothing
/// of it is kept across a restart: a message not yet given is never given later.
/// </summary>
internal sealed class OwnerWords
{
    private readonly Lock _gate = new();
    private readonly LinkedList<OwnerMessage> _waiting = [];
    private bool _carrying;

    /// <summary>Whether the harness is carrying a chain of the session's turns now: one runs, or the next is about to start.</summary>
    public bool Carrying
    {
        get
        {
            lock (_gate)
            {
                return _carrying;
            }
        }
    }

    /// <summary>A message for the chain that runs now, queued after those waiting; null when no chain runs, and then nothing is queued.</summary>
    public OwnerMessage? Queue(string text)
    {
        var message = new OwnerMessage(text, this);
        lock (_gate)
        {
            if (!_carrying)
            {
                return null;
            }

            message.Node = _waiting.AddLast(message);
        }

        return message;
    }

    /// <summary>A message that is not queued: the first turn of a chain that is about to start (a resume or a continue with a message).</summary>
    public OwnerMessage Single(string text) => new(text, this);

    /// <summary>A chain of turns begins: messages may be queued for it.</summary>
    public void Begin()
    {
        lock (_gate)
        {
            _carrying = true;
        }
    }

    /// <summary>The first message waiting, taken off the queue; null when none waits.</summary>
    public OwnerMessage? Take()
    {
        lock (_gate)
        {
            if (_waiting.First is not { } first)
            {
                return null;
            }

            _waiting.RemoveFirst();
            first.Value.Node = null;
            return first.Value;
        }
    }

    /// <summary>The chain has ended: no message is queued any more, and each still waiting is refused with <paramref name="why"/>.</summary>
    public void End(Func<string> why)
    {
        ArgumentNullException.ThrowIfNull(why);
        OwnerMessage[] left;
        lock (_gate)
        {
            _carrying = false;
            left = [.. _waiting];
            _waiting.Clear();
            foreach (OwnerMessage message in left)
            {
                message.Node = null;
            }
        }

        if (left.Length > 0)
        {
            string words = why();
            foreach (OwnerMessage message in left)
            {
                message.Refuse(words);
            }
        }
    }

    internal void Withdraw(OwnerMessage message)
    {
        lock (_gate)
        {
            if (message.Node is { } node)
            {
                _waiting.Remove(node);
                message.Node = null;
            }
        }
    }
}
