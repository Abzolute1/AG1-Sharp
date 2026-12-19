using Ag1.Domain.Ports;

namespace Ag1.Security.Windows.Tests.Support;

/// <summary>The journal's side of the vault, in memory: the rows it keeps and every change it was told to record.</summary>
internal sealed class MemoryCipherStore : ISecretCipherStore
{
    private readonly Dictionary<(string Kind, string Name), byte[]> _rows = [];

    /// <summary>Each change as it would be recorded: <c>set kind/name fingerprint</c> or <c>deleted kind/name</c>.</summary>
    public List<string> Records { get; } = [];

    public bool RefuseWrites { get; set; }

    public bool LoseReply { get; set; }

    public Task? PendingWrite { get; set; }

    /// <summary>The ciphertext kept for <paramref name="kind"/>/<paramref name="name"/>, or null.</summary>
    public byte[]? Row(string kind, string name) => _rows.GetValueOrDefault((kind, name));

    public ValueTask SetAsync(string kind, string name, ReadOnlyMemory<byte>? ciphertext, string fingerprint, CancellationToken cancellationToken)
    {
        if (RefuseWrites)
        {
            throw new IOException("Simulated journal failure.");
        }

        if (PendingWrite is { } pending)
        {
            return new ValueTask(pending);
        }

        if (ciphertext is { } cipher)
        {
            _rows[(kind, name)] = cipher.ToArray();
        }
        else
        {
            _rows.Remove((kind, name));
        }

        Records.Add($"set {kind}/{name} {fingerprint}");
        return LoseReply ? ValueTask.FromException(new IOException("Lost journal reply.")) : ValueTask.CompletedTask;
    }

    public ValueTask<byte[]?> FindAsync(string kind, string name, CancellationToken cancellationToken) =>
        ValueTask.FromResult(_rows.TryGetValue((kind, name), out byte[]? cipher) ? cipher.ToArray() : null);

    public ValueTask DeletedAsync(string kind, string name, CancellationToken cancellationToken)
    {
        if (RefuseWrites)
        {
            throw new IOException("Simulated journal failure.");
        }

        _rows.Remove((kind, name));
        Records.Add($"deleted {kind}/{name}");
        return ValueTask.CompletedTask;
    }
}
