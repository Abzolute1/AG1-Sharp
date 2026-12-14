namespace Ag1.Testing.Containment;

/// <summary>One slot of a <see cref="ContainerPool"/>, held until disposed or until the process ends, however it ends.</summary>
public sealed class ContainerLease : IDisposable
{
    private readonly FileStream _held;

    internal ContainerLease(int slot, string stem, FileStream held)
    {
        Slot = slot;
        Stem = stem;
        _held = held;
    }

    /// <summary>The slot's number.</summary>
    public int Slot { get; }

    /// <summary>The container stem the slot names.</summary>
    public string Stem { get; }

    /// <summary>Gives the slot back.</summary>
    public void Dispose() => _held.Dispose();
}
