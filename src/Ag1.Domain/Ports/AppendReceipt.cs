using Ag1.Domain.Primitives;

namespace Ag1.Domain.Ports;

/// <summary>The acknowledgement of a committed batch. It is produced only after the transaction has committed.</summary>
/// <param name="FirstSeq">The sequence number of the batch's first event.</param>
/// <param name="LastSeq">The sequence number of the batch's last event.</param>
/// <param name="NewVersion">The stream's version after the batch.</param>
public sealed record AppendReceipt(Seq FirstSeq, Seq LastSeq, StreamVersion NewVersion)
{
    /// <summary>
    /// True when the batch repeated one that had already committed (same idempotency key and digest, or the same
    /// settlement). Nothing was appended; <see cref="AppendReceipt.FirstSeq"/> and <see cref="AppendReceipt.LastSeq"/>
    /// identify the original event and <see cref="AppendReceipt.NewVersion"/> is the stream's unchanged version.
    /// </summary>
    public bool WasReplay { get; init; }

    /// <summary>
    /// The time the writer stamped on every event of the batch, the one its rules judged by (plan revision 38: a
    /// lease's expiry is that time plus its minutes). Unset for a replay, which appended nothing.
    /// </summary>
    public DateTimeOffset OccurredUtc { get; init; }
}
