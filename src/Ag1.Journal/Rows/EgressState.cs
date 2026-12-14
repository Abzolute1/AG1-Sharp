namespace Ag1.Journal.Rows;

/// <summary>Where a request the Host was asked to make stands (the <c>egress_requests</c> projection).</summary>
public enum EgressState
{
    /// <summary>Recorded, and not closed. A crash leaves a request so; nothing more is known about it.</summary>
    Requested = 0,

    /// <summary>The answer is complete and stored.</summary>
    Completed,

    /// <summary>A rule refused it; nothing was sent.</summary>
    Denied,

    /// <summary>The connection or the transfer failed, or it was stopped.</summary>
    Failed,
}
