namespace Ag1.Kernel.Sessions;

/// <summary>
/// The sources a session's <c>session.tainted</c> events recorded (plan revision 83, design notes C28): distinct,
/// in order, at most <see cref="Max"/>, each cut at <see cref="MaxLength"/> characters. Kept for an approver to be shown; nothing
/// decides on them.
/// </summary>
internal sealed class TaintSourceList
{
    /// <summary>The most sources kept.</summary>
    public const int Max = 8;

    /// <summary>The longest source kept, in UTF-16 units.</summary>
    public const int MaxLength = 200;

    private readonly List<string> _sources = [];

    /// <summary>The sources, in the order they were first recorded.</summary>
    public IReadOnlyList<string> Sources => _sources;

    /// <summary>Keeps <paramref name="source"/>, cut, unless it is already kept or the list is full.</summary>
    public void Add(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        string kept = source.Length <= MaxLength ? source : source[..MaxLength];
        if (_sources.Count < Max && !_sources.Contains(kept, StringComparer.Ordinal))
        {
            _sources.Add(kept);
        }
    }
}
