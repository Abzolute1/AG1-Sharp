namespace Ag1.Providers;

/// <summary>What a provider answered a <see cref="ProviderListing"/> request with.</summary>
/// <param name="Status">The HTTP status.</param>
/// <param name="Body">The body of a 2xx answer, unread and untrusted; null otherwise.</param>
/// <param name="Words">The provider's own words about a failed one, cleaned; null when it gave none or did not fail.</param>
public sealed record ListingAnswer(int Status, ReadOnlyMemory<byte>? Body, string? Words)
{
    /// <summary>Whether the provider accepted the request.</summary>
    public bool Ok => Status is >= 200 and < 300;

    /// <summary>Whether the provider refused the key: 401 or 403.</summary>
    public bool KeyRefused => Status is 401 or 403;

    /// <summary>Says the status and how long the body is, never what it holds.</summary>
    public override string ToString() => $"HTTP {Status}, {Body?.Length ?? 0} bytes";
}
