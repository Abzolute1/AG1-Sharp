using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Testing.Providers;

namespace Ag1.Providers.Tests;

/// <summary>
/// The key check's GET (provider setup of 2026-12-03): a good answer's body is handed back unread; a failed one gives the provider's own
/// words, cleaned, with a key it echoes redacted; a body over the bound is refused rather than read.
/// </summary>
public sealed class ProviderListingTests
{
    private static readonly EgressRequest Get = new("GET", new Uri("https://api.example.test/v1/models"), [], [new SecretHeader("authorization", "example", "Bearer ")], Body: null, new EgressScope(["https://api.example.test"], Local: false));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_good_answer_s_body_is_handed_back()
    {
        var egress = ScriptedEgress.Serving("""{"data":[{"id":"m"}]}"""u8.ToArray(), status: 200, contentType: "application/json");

        ListingAnswer answer = await ProviderListing.GetAsync(egress, Get, TimeProvider.System, Ct);

        Assert.True(answer.Ok);
        Assert.Equal("""{"data":[{"id":"m"}]}""", Encoding.UTF8.GetString(answer.Body!.Value.Span));
        Assert.Null(answer.Words);
    }

    [Fact]
    public async Task A_refused_key_gives_the_provider_s_words_with_an_echoed_key_redacted()
    {
        const string Key = "sk-listing-echo-0123456789";
        using (var told = new SecretValue(Key))
        {
            Redactor.Shared.Tell(told);
        }

        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes("{\"error\":{\"message\":\"Incorrect API key provided: " + Key + "\\nCheck it.\"}}"), status: 401, contentType: "application/json");

        ListingAnswer answer = await ProviderListing.GetAsync(egress, Get, TimeProvider.System, Ct);

        Assert.True(answer.KeyRefused);
        Assert.Null(answer.Body);
        Assert.Contains("Incorrect API key provided", answer.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, answer.Words, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", answer.Words, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, answer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_body_over_the_bound_is_refused_unread()
    {
        var egress = ScriptedEgress.Serving(new byte[ProviderListing.MaxBody + 1], status: 200, contentType: "application/json");

        Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => ProviderListing.GetAsync(egress, Get, TimeProvider.System, Ct));

        Assert.Equal(ErrorCodes.ProviderResponseMalformed, refused.Code);
    }
}
