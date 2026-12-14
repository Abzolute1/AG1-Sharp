using Ag1.Domain.Providers;

namespace Ag1.Kernel.Context.Working;

/// <summary>
/// What a provider's prompt cache is, as far as the rewrite scheduler and Auto need to know (context pass 2B): whether it keeps one, how
/// long an unused prefix lives in it, and whether that is known for certain. A rewrite after a longer pause than the lifetime costs nothing
/// in cache, because nothing is left to lose. Where the cache is not known for certain, what the session measures decides: a provider that
/// has answered several times and never reported a cached token is taken to keep none that works.
/// </summary>
/// <param name="Kept">Whether the provider caches a request's prefix for the next one.</param>
/// <param name="Lifetime">How long an unused prefix stays cached; null when nothing but another prompt replaces it.</param>
/// <param name="Known">Whether <paramref name="Kept"/> is certain, so that no measurement overrides it.</param>
public sealed record PromptCacheFacts(bool Kept, TimeSpan? Lifetime, bool Known = false)
{
    /// <summary>
    /// How long a hosted provider keeps an unused prefix when the catalog says nothing: five minutes, the shortest that the large
    /// providers document (Anthropic's default cache, OpenAI's in-memory cache at its shortest). Erring short only rewrites for free a
    /// little early; erring long would rewrite a warm cache.
    /// </summary>
    public static readonly TimeSpan HostedLifetime = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The facts for <paramref name="profile"/>: a server on this machine or the owner's network (llama.cpp, which this harness asks to keep
    /// the prompt with <c>cache_prompt</c>) keeps its slot's prefix until another prompt replaces it, whether or not it reports that it did;
    /// a hosted provider is taken to keep one for <see cref="HostedLifetime"/> until the session's answers show otherwise.
    /// </summary>
    public static PromptCacheFacts For(ProviderProfile profile) =>
        profile.SelfHosted ? new PromptCacheFacts(Kept: true, Lifetime: null, Known: true) : new PromptCacheFacts(Kept: true, HostedLifetime);
}
