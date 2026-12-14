namespace Ag1.Contracts.Ipc;

/// <summary>The seven kinds of IPC message (design spec §7.5).</summary>
public enum EnvelopeKind
{
    /// <summary><c>hello</c>: the first message each side sends.</summary>
    Hello = 0,

    /// <summary><c>hello_ack</c>: the host's reply to a hello.</summary>
    HelloAck,

    /// <summary><c>request</c>: asks the peer to run a method.</summary>
    Request,

    /// <summary><c>response</c>: answers the request with the same id.</summary>
    Response,

    /// <summary><c>event</c>: an unsolicited notification.</summary>
    Event,

    /// <summary><c>cancel</c>: withdraws the request with the same id.</summary>
    Cancel,

    /// <summary><c>error</c>: the request with the same id failed, or the connection is about to close.</summary>
    Error,
}
