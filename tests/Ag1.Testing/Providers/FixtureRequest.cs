namespace Ag1.Testing.Providers;

/// <summary>A request as the fixture server read it.</summary>
/// <param name="Method">The method.</param>
/// <param name="Target">The request target, the path and query.</param>
/// <param name="Headers">The headers, in order.</param>
/// <param name="Body">The body.</param>
public sealed record FixtureRequest(string Method, string Target, IReadOnlyList<KeyValuePair<string, string>> Headers, ReadOnlyMemory<byte> Body)
{
    /// <summary>The first value of <paramref name="name"/>, or null.</summary>
    public string? Header(string name) =>
        Headers.Where(header => string.Equals(header.Key, name, StringComparison.OrdinalIgnoreCase)).Select(static header => header.Value).FirstOrDefault();
}
