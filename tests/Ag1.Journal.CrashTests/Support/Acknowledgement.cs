namespace Ag1.Journal.CrashTests.Support;

/// <summary>One <c>ACK &lt;lastSeq&gt; &lt;iteration&gt;</c> line of the crash writer.</summary>
/// <param name="LastSeq">The sequence number of the last event of the acknowledged batch.</param>
/// <param name="Iteration">The 1-based number of the batch.</param>
internal sealed record Acknowledgement(long LastSeq, int Iteration);
