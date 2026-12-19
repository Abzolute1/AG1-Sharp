using Ag1.Contracts.Model;
using Ag1.Domain.Canonical;

namespace Ag1.Kernel.Context.Recorded;

/// <summary>
/// A first compile after a restart can archive thousands of messages when the window shrinks. Reuse the
/// exact journal JSON just read, only for the object it decoded to. Bound the extra memory even for a
/// conversation with many tiny messages. Older multi-line data must still go through the one-line codec.
/// </summary>
internal sealed class RestoredLines
{
    private readonly Dictionary<ModelMessage, byte[]> _bytes = new(ReferenceEqualityComparer.Instance);
    private int _remaining = 16 * 1024 * 1024;

    public void Remember(ModelMessage message, byte[] bytes)
    {
        const int PerEntry = 128;
        if (bytes.Length <= _remaining - PerEntry && bytes.Length <= CanonicalJson.MaxInputBytes
            && !bytes.AsSpan().ContainsAny((byte)'\r', (byte)'\n') && _bytes.TryAdd(message, bytes))
        {
            _remaining -= bytes.Length + PerEntry;
        }
    }

    public byte[]? Find(ModelMessage message) => _bytes.GetValueOrDefault(message);
}
