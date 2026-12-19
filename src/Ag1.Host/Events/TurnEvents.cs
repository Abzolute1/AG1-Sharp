using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Host.Events;

/// <summary>What the journal holds of one turn, gathered from its events, for <see cref="ConversationReader"/>.</summary>
internal sealed class TurnEvents(TurnId turnId, long seq, Sha256Digest prompt)
{
    public TurnId TurnId { get; } = turnId;

    public long Seq { get; } = seq;

    public Sha256Digest Prompt { get; } = prompt;

    public SessionImageCreated? Image { get; init; }

    public Sha256Digest? UploadedImage { get; init; }

    public Dictionary<int, DateTimeOffset> Requested { get; } = [];

    public Dictionary<int, Sha256Digest> Updates { get; } = [];

    public List<(TurnModelResponded Responded, DateTimeOffset At)> Responses { get; } = [];

    public (TurnOutcome Outcome, long Seq, DateTimeOffset? At)? Ended { get; set; }

    public DateTimeOffset StartedUtc { get; init; }

    /// <summary>Which of the goal's turns the harness started it as (plan revision 171); null for the owner's turns.</summary>
    public int? GoalTurn { get; init; }

    /// <summary>Whether the session's goal had not ended when the turn ended (row D-P8-122).</summary>
    public bool UnderGoal { get; set; }

    /// <summary>The replies offered for the question that ended it, and the owner's answer (2026-12-10).</summary>
    public OfferBodies Offers { get; } = new();

    /// <summary>The skills loaded in it, each once, in the order first loaded (skills of 2026-12-10).</summary>
    public List<string> Skills { get; } = [];
}
