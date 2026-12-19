using Ag1.Contracts.Events;
using Ag1.Contracts.Model;

namespace Ag1.Kernel.Context.Compiler;

/// <summary>One message of the branch while a compile works on it: its rung, what it projects to, and what it costs.</summary>
internal sealed class Slot
{
    public Slot(int index, BranchItem item, Rung rung)
    {
        Index = index;
        Item = item;
        Rung = rung;
        InitialRung = rung;
    }

    /// <summary>The rung the ledger gave the message when the compile began.</summary>
    public Rung InitialRung { get; }

    /// <summary>What the projection held for the message when the compile began; null when it held nothing.</summary>
    public ModelMessage? InitialMessage { get; set; }

    /// <summary>What the message cost when the compile began, as the ledger had it (context pass 2B: what a rewrite makes the provider read again).</summary>
    public int InitialTokens { get; set; }

    /// <summary>Whether the message was in the projection when the compile began.</summary>
    public bool InitiallyProjected => InitialMessage is not null;

    private List<Slot>? _results;

    public bool HasResults => _results is { Count: > 0 };

    /// <summary>For an answer: the results of its tool calls. For a result: empty.</summary>
    public List<Slot> Results => _results ??= new List<Slot>(1);

    public int Index { get; }

    public BranchItem Item { get; }

    public Rung Rung { get; set; }

    /// <summary>Whether this pass already recorded the slot in its list of changes.</summary>
    public bool Changed { get; set; }

    /// <summary>Whether the protected window or a lease keeps this message from being reduced.</summary>
    public bool Protected { get; set; }

    /// <summary>Whether this is a skill read that stays in view within the skills' share (<see cref="SkillPins"/>): no stub, eviction or pruning takes it.</summary>
    public bool Pinned { get; set; }

    /// <summary>Whether a lease the compiler granted keeps this result whole: then it is sent as it was written (audit 2026-12-02, V10).</summary>
    public bool LeaseHeld { get; set; }

    /// <summary>Whether the message's call and result identities are sound, so that reducing it cannot split a pair (CV-3).</summary>
    public bool Paired { get; set; }

    /// <summary>What the request carries for the message; null when it carries nothing.</summary>
    public ModelMessage? Message
    {
        get
        {
            if (Deferred is { } pending)
            {
                field = ContextCompiler.Materialize((ResultItem)Item, Rung, pending.Text, pending.Options);
                Deferred = null;
            }

            return field;
        }

        set
        {
            Deferred = null;
            field = value;
        }
    }

    /// <summary>The pending result, including the body when it must not be reconstructed.</summary>
    public (string? Text, CompileOptions Options)? Deferred { get; set; }

    /// <summary>The estimated tokens of <see cref="Message"/> on the request's wire.</summary>
    public int Tokens { get; set; }

    /// <summary>For a recorded tail: the tail before it in the same user turn; null for the first of a turn and for any other message.</summary>
    public Slot? PreviousTail { get; set; }

    /// <summary>For a recorded tail: the tail after it in the same user turn, whose cost may change when this one leaves (V8).</summary>
    public Slot? NextTail { get; set; }

    /// <summary>Whether a slot is an answer that the projection shows with reasoning now.</summary>
    public bool HasReasoning()
    {
        if (Item is AssistantItem answer && Rung < Rung.ThinkingDropped && Message is not null)
        {
            IReadOnlyList<AssistantBlock> blocks = answer.Message.Blocks;
            for (int index = 0; index < blocks.Count; index++)
            {
                if (blocks[index] is ThinkingBlock or OpaqueBlock)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Whether the message is currently a stub of a stored result.</summary>
    public bool IsStub => Item is ResultItem { Stored: not null } && Rung >= Rung.ResultStub;
}
