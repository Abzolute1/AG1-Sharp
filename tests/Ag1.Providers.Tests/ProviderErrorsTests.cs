using System.Text;
using Ag1.Domain.Errors;
using Ag1.Testing;

namespace Ag1.Providers.Tests;

/// <summary>
/// Classification (design spec P5.4 contract 8, AC-5.08 for the table; plan revision 62, C5; plan revision 63, C4): every row of the table,
/// the type before the status, and no part of a failure's message ever decides its class, but for one fixed, anchored sentence that
/// the one reader of a failure's words, <c>ProviderFailure</c>, recognises (audit 2026-12-02, V3).
/// </summary>
public sealed class ProviderErrorsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(429, null, "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(500, null, "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(502, null, "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(503, null, "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(504, null, "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(529, null, "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(null, "rate_limit_error", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(null, "overloaded_error", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(null, "api_error", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(413, null, "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData(null, "request_too_large", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData(400, null, "AG1-PRV-019", ErrorClass.External)]
    [InlineData(404, null, "AG1-PRV-019", ErrorClass.External)]
    [InlineData(422, null, "AG1-PRV-019", ErrorClass.External)]
    [InlineData(null, "invalid_request_error", "AG1-PRV-019", ErrorClass.External)]
    [InlineData(null, "not_found_error", "AG1-PRV-019", ErrorClass.External)]
    [InlineData(401, null, "AG1-PRV-020", ErrorClass.External)]
    [InlineData(402, null, "AG1-PRV-020", ErrorClass.External)]
    [InlineData(403, null, "AG1-PRV-020", ErrorClass.External)]
    [InlineData(null, "authentication_error", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(null, "permission_error", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(null, "billing_error", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(400, "request_too_large", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData(500, "invalid_request_error", "AG1-PRV-019", ErrorClass.External)]
    [InlineData(429, "a_type_not_known", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(409, null, "AG1-PRV-019", ErrorClass.External)]
    [InlineData(501, null, "AG1-PRV-019", ErrorClass.External)]
    [InlineData(null, null, "AG1-PRV-019", ErrorClass.External)]
    [InlineData(null, "server_error", "AG1-PRV-017", ErrorClass.Transient)]
    [InlineData(null, "unavailable_error", "AG1-PRV-024", ErrorClass.Transient)]
    [InlineData(400, "exceed_context_size_error", "AG1-PRV-018", ErrorClass.Capacity)]
    [InlineData(null, "not_supported_error", "AG1-PRV-019", ErrorClass.External)]
    [InlineData(429, "insufficient_quota", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(401, "invalid_request_error", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(403, "rate_limit_error", "AG1-PRV-020", ErrorClass.External)]
    [InlineData(402, "server_error", "AG1-PRV-020", ErrorClass.External)]
    public void Every_row_of_the_table_has_its_class_and_the_authentication_statuses_then_a_known_type_decide_first(int? status, string? type, string code, ErrorClass errorClass)
    {
        ErrorCode classified = ProviderErrors.Classify(status, type);

        Assert.Equal((code, errorClass), (classified.Value, classified.Class));
    }

    [Theory]
    [InlineData("rate limit exceeded, overloaded, retry later")]
    [InlineData("prompt is too long: request_too_large")]
    [InlineData("invalid x-api-key")]
    public async Task The_words_of_a_message_never_change_the_class(string message)
    {
        string body = $$$"""{"type":"error","error":{"type":"invalid_request_error","message":"{{{message}}}"}}""";

        string? type = await ProviderErrors.ReadTypeAsync(new MemoryStream(Encoding.UTF8.GetBytes(body)), Ct);

        Assert.Equal("invalid_request_error", type);
        Assert.Equal(ErrorCodes.ProviderRejected, ProviderErrors.Classify(400, type));
        Assert.Null(ProviderErrors.TypeOf(Encoding.UTF8.GetBytes($$$"""{"error":{"message":"{{{message}}}"}}""")));
    }

    [Theory]
    [InlineData("prompt is too long: 1048577 tokens > 1000000 maximum", true)]
    [InlineData("prompt is too long: 200001 tokens > 200000 maximum", true)]
    [InlineData("prompt is too long: 200000 tokens > 200000 maximum", false)]
    [InlineData("prompt is too long: 200001 tokens > 200000 maximum.", false)]
    [InlineData("Prompt is too long: 200001 tokens > 200000 maximum", false)]
    [InlineData("error: prompt is too long: 200001 tokens > 200000 maximum", false)]
    [InlineData("prompt is too long: request_too_large", false)]
    [InlineData("prompt is too long: 200001 tokens", false)]
    [InlineData("prompt is too long: -5 tokens > 2 maximum", false)]
    [InlineData("prompt is too long: 99999999999999999999 tokens > 2 maximum", false)]
    public async Task Anthropics_sentence_for_a_prompt_longer_than_the_window_whole_and_alone_is_a_capacity_failure(string message, bool overflow)
    {
        // Audit 2026-12-02, V3: the one sentence the API answers an over-long prompt with, read by the one reader of a failure's words.
        byte[] body = Encoding.UTF8.GetBytes($$$"""{"type":"error","error":{"type":"invalid_request_error","message":"{{{message}}}"}}""");

        string? type = await ProviderErrors.ReadTypeAsync(new MemoryStream(body), Ct);

        Assert.Equal(overflow ? ErrorCodes.ProviderCapacity : ErrorCodes.ProviderRejected, ProviderErrors.Classify(400, type));
        Assert.Equal(ErrorCodes.ProviderAuthentication, ProviderErrors.Classify(401, type));
        Assert.Equal(ErrorCodes.ProviderRejected, ProviderErrors.Classify(400, ProviderErrors.TypeOf(Encoding.UTF8.GetBytes($$$"""{"error":{"type":"not_found_error","message":"{{{message}}}"}}"""))));
    }

    [Fact]
    public void No_source_of_the_classification_reads_a_message()
    {
        // AC-5.08: the classifier takes the status and the type, and nothing in it names a message member.
        string source = File.ReadAllText(RepositoryPaths.Source("Ag1.Providers", "ProviderErrors.cs"));

        Assert.DoesNotContain("\"message\"", source, StringComparison.Ordinal);
        Assert.Equal(["status", "type"], typeof(ProviderErrors).GetMethod(nameof(ProviderErrors.Classify))!.GetParameters().Select(static parameter => parameter.Name!), StringComparer.Ordinal);
    }

    [Fact]
    public async Task An_error_body_is_read_for_its_type_up_to_64_KiB_and_anything_else_has_none()
    {
        string type = """{"error":{"type":"overloaded_error"}}""";
        byte[] padded = Encoding.UTF8.GetBytes(type + new string(' ', ProviderErrors.MaxBodyBytes - type.Length));
        byte[] over = Encoding.UTF8.GetBytes(new string(' ', ProviderErrors.MaxBodyBytes) + type);

        Assert.Equal("overloaded_error", await ProviderErrors.ReadTypeAsync(new MemoryStream(padded), Ct));
        Assert.Null(await ProviderErrors.ReadTypeAsync(new MemoryStream(over), Ct));
        Assert.Null(ProviderErrors.TypeOf("[1]"u8));
        Assert.Null(ProviderErrors.TypeOf("""{"error":"x"}"""u8));
        Assert.Null(ProviderErrors.TypeOf("""{"error":{"type":5}}"""u8));
        Assert.Null(ProviderErrors.TypeOf("not json"u8));
        Assert.Null(ProviderErrors.TypeOf([]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => ProviderErrors.ReadTypeAsync(null!, Ct));
    }
}
