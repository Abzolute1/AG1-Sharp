namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// Where the words of the running line come from (D-P8-65; the owner, 2026-12-04: the line says only what the Host really knows). Each
/// value is one kind of event the Host sends, or the absence of any for a while; the line never says anything that is not one of them.
/// </summary>
public enum LiveSource
{
    /// <summary>No signal yet: the turn is open and nothing more specific is known ("Working").</summary>
    Working,

    /// <summary><c>turn.activity</c> <c>waiting</c>: a request was sent and nothing of its answer has arrived ("Waiting for the model").</summary>
    Waiting,

    /// <summary>Nothing has arrived from the model for <see cref="StatusBlock.Quiet"/> or longer ("Waiting for the model · no output for 40s").</summary>
    Stalled,

    /// <summary><c>turn.thinking</c>: the model's reasoning streams ("Thinking").</summary>
    Thinking,

    /// <summary><c>turn.text</c>: the answer's own text streams, and is itself the readout ("Writing").</summary>
    Answer,

    /// <summary><c>turn.activity</c> <c>drafting</c>: the model writes a tool call ("Writing index.html · 48 KB").</summary>
    Drafting,

    /// <summary><c>turn.rate</c>: the server counts tokens the streams do not show ("Generating · 1,240 tokens").</summary>
    Generating,

    /// <summary><c>turn.tool</c> and the Host's record: a tool runs ("Running the tests", "Adding to-dos · 7 of 11").</summary>
    Running,

    /// <summary><c>approval.requested</c>: an action waits for the person ("Waiting for your answer").</summary>
    Asking,

    /// <summary><c>turn.retry</c>: the request failed part-way and is sent again ("Retrying").</summary>
    Retrying,

    /// <summary><c>turn.activity</c> <c>reading</c>: the server on this PC reads the prompt ("Reading the conversation · 12,288 of 28,924 tokens").</summary>
    Reading,

    /// <summary><c>turn.activity</c> <c>server-away</c>: the model server on this PC does not answer and the request waits for it.</summary>
    ServerAway,

    /// <summary>An image tool is generating a picture.</summary>
    CreatingImage,

    /// <summary>An image tool is editing a supplied picture.</summary>
    EditingImage,
}
