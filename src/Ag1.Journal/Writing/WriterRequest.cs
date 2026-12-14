namespace Ag1.Journal.Writing;

/// <summary>Something queued for the journal task. Every request is answered exactly once.</summary>
internal abstract class WriterRequest
{
    private protected WriterRequest()
    {
    }

    /// <summary>
    /// The writer's generation when the request was queued: how many times it had reopened on a new epoch (audit J4). A
    /// write of an earlier generation was meant for an epoch that faulted; it is failed, never written in the next one.
    /// </summary>
    public int Generation { get; set; }

    /// <summary>Answers the request with a failure.</summary>
    public abstract void Fail(Exception error);
}
