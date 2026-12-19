namespace Ag1.Contracts.Ipc;

/// <summary>The states of <c>turn.activity</c> (D-P8-65).</summary>
public static class TurnActivityStates
{
    /// <summary>A request was sent to the model and nothing of its answer has arrived yet.</summary>
    public const string Waiting = "waiting";

    /// <summary>Generating a picture without a reference.</summary>
    public const string CreatingImage = "creating-image";

    /// <summary>Editing a picture using a verified reference.</summary>
    public const string EditingImage = "editing-image";

    /// <summary>The model is writing a tool call's arguments.</summary>
    public const string Drafting = "drafting";

    /// <summary>A server on this PC reads the prompt and has said how far it is (2026-12-04, D-P8-74).</summary>
    public const string Reading = "reading";

    /// <summary>The model server on this PC does not answer, and the request waits for it to come back (2026-12-04, D-P8-74).</summary>
    public const string ServerAway = "server-away";
}
