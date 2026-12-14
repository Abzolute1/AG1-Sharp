namespace Ag1.Journal.Writing;

/// <summary>
/// A change of the vault (plan revision 90, C35), run on the journal task as every write is, in one transaction: the
/// <c>secrets</c> row is put when <see cref="Ciphertext"/> is given and removed otherwise, and <c>secret.set</c> (when
/// <see cref="Fingerprint"/> is given) or <c>secret.deleted</c> is appended to the journal's own stream.
/// </summary>
internal sealed class SecretRequest(string kind, string name, byte[]? ciphertext, string? fingerprint) : WriterRequest
{
    public string Kind { get; } = kind;

    public string Name { get; } = name;

    /// <summary>The DPAPI ciphertext of a large value, or null when the value is not kept in the journal.</summary>
    public byte[]? Ciphertext { get; } = ciphertext;

    /// <summary>The new value's fingerprint for a set; null for a delete.</summary>
    public string? Fingerprint { get; } = fingerprint;

    /// <summary>Completes with whether a row was there before.</summary>
    public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override void Fail(Exception error) => Completion.TrySetException(error);
}
