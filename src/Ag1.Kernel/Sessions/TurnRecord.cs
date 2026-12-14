using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Sessions;

/// <summary>One turn of a session as its events describe it.</summary>
internal sealed class TurnRecord
{
    public TurnRecord(TurnId id, Sha256Digest prompt)
    {
        Id = id;
        Prompt = prompt;
    }

    public TurnId Id { get; }

    /// <summary>The digest of the user's message, which is stored as a blob.</summary>
    public Sha256Digest Prompt { get; }

    /// <summary>The digest of each answered model request's stored response, in order.</summary>
    public List<(Sha256Digest Response, StopReason Stop)> Responses { get; } = [];

    /// <summary>How many model requests of this turn were recorded as leaving for the model.</summary>
    public int RequestsSent { get; set; }

    /// <summary>How the turn ended; null while it is open.</summary>
    public TurnOutcome? Outcome { get; set; }
}
