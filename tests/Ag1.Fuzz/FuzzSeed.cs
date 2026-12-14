namespace Ag1.Fuzz;

/// <summary>One seed of a corpus: its name, which is its file's name without <c>.hex</c>, and its bytes.</summary>
public sealed record FuzzSeed(string Name, ReadOnlyMemory<byte> Bytes)
{
    /// <summary>The seed's file in the corpus directory.</summary>
    public string FileName => Name + ".hex";
}
