using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.Tokens;

/// <summary>
/// AC-5.15's exact count (P5.4 contract 10, AS-21, T-72; plan revision 65, design notes C4):
/// one <c>POST /tokenize</c> to a local server, its answer read as the length of <c>tokens</c>; anything else, in time
/// or not, is no count and no error; a remote profile is never asked; only the caller's cancellation propagates.
/// </summary>
public sealed class TokenizeTests
{
    private const string Text = "Résumé \"quoted\"\nline two";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_count_is_the_length_of_the_tokens_the_local_server_answers()
    {
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes("""{"tokens":[1,2,3,40000,5,0,7],"other":{"n":[1]}}"""), status: 200, contentType: "application/json");

        int? count = await new LocalTokenizer(egress, new FakeTimeProvider()).CountAsync(Text, ProviderProfile.LocalDefault, Ct);

        Assert.Equal(7, count);
        EgressRequest sent = Assert.Single(egress.Sent);
        Assert.Equal(("POST", "http://127.0.0.1:8080/tokenize"), (sent.Method, sent.Uri.AbsoluteUri));
        Assert.Equal("{\"content\":\"R\\u00E9sum\\u00E9 \\u0022quoted\\u0022\\nline two\"}", Encoding.UTF8.GetString(sent.Body!.Value.Span));
        Assert.Equal(Text, System.Text.Json.JsonDocument.Parse(sent.Body!.Value).RootElement.GetProperty("content").GetString());
        Assert.Equal([new KeyValuePair<string, string>("content-type", "application/json")], sent.Headers);
        Assert.Empty(sent.SecretHeaders);
        Assert.True(sent.Scope.Local);
    }

    [Fact]
    public async Task A_base_url_with_a_path_keeps_it()
    {
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes("""{"tokens":[]}"""), status: 200, contentType: "application/json");
        ProviderProfile profile = ProviderProfile.LocalDefault with { BaseUrl = new Uri("http://127.0.0.1:8080/llama/") };

        Assert.Equal(0, await new LocalTokenizer(egress, new FakeTimeProvider()).CountAsync(Text, profile, Ct));
        Assert.Equal("http://127.0.0.1:8080/llama/tokenize", Assert.Single(egress.Sent).Uri.AbsoluteUri);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(405)]
    [InlineData(500)]
    [InlineData(503)]
    [InlineData(201)]
    [InlineData(401)]
    public async Task Any_status_but_200_is_no_count(int status)
    {
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes("""{"tokens":[1,2]}"""), status: status, contentType: "application/json");

        Assert.Null(await new LocalTokenizer(egress, new FakeTimeProvider()).CountAsync(Text, ProviderProfile.LocalDefault, Ct));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"tokens":3}""")]
    [InlineData("""{"tokens":null}""")]
    [InlineData("""{"tokens":[1,"a"]}""")]
    [InlineData("""{"tokens":[1,-2]}""")]
    [InlineData("""{"tokens":[1,2.5]}""")]
    [InlineData("""{"tokens":[{"id":1,"piece":"a"}]}""")]
    [InlineData("""{"tokens":[1,2]""")]
    [InlineData("""{"tokens":[1,2]} {}""")]
    [InlineData("""{"tokens":[1],"tokens":[1,2]}""")]
    [InlineData("""{"tokens":[[1]]}""")]
    public void A_malformed_answer_is_no_count(string body)
    {
        Assert.Null(LocalTokenizer.Count(Encoding.UTF8.GetBytes(body)));
    }

    [Fact]
    public async Task An_answer_longer_than_the_text_can_need_is_no_count()
    {
        string text = "abc";
        int limit = LocalTokenizer.BytesBesides + (LocalTokenizer.BytesPerTextByte * 3);
        byte[] fits = Padded(limit);
        byte[] over = Padded(limit + 1);

        Assert.Equal(1, await new LocalTokenizer(ScriptedEgress.Serving(fits, status: 200, contentType: "application/json"), new FakeTimeProvider()).CountAsync(text, ProviderProfile.LocalDefault, Ct));
        Assert.Null(await new LocalTokenizer(ScriptedEgress.Serving(over, status: 200, contentType: "application/json"), new FakeTimeProvider()).CountAsync(text, ProviderProfile.LocalDefault, Ct));

        // One token, with white space after it to the length given.
        static byte[] Padded(int length)
        {
            byte[] start = Encoding.UTF8.GetBytes("{\"tokens\":[1]}");
            return [.. start, .. Enumerable.Repeat((byte)' ', length - start.Length)];
        }
    }

    [Theory]
    [InlineData("AG1-PRV-008")]
    [InlineData("AG1-PRV-011")]
    [InlineData("AG1-PRV-012")]
    [InlineData("AG1-PRV-014")]
    [InlineData("AG1-PRV-015")]
    public async Task A_refusal_or_failure_of_the_egress_is_no_count_and_no_error(string code)
    {
        ErrorCode failure = code switch
        {
            "AG1-PRV-008" => ErrorCodes.OfflineViolation,
            "AG1-PRV-011" => ErrorCodes.ProviderOriginRefused,
            "AG1-PRV-012" => ErrorCodes.ProviderAddressRefused,
            "AG1-PRV-014" => ErrorCodes.ProviderConnectFailed,
            _ => ErrorCodes.ProviderTransferFailed,
        };
        Assert.Equal(code, failure.Value);
        var refused = new ScriptedEgress((_, _) => throw new Ag1Exception(failure, "refused"));
        var reset = new ScriptedEgress((_, _) => throw new IOException("reset"));
        var cut = ScriptedEgress.Serving([], status: 200, contentType: "application/json");
        var failing = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(new FailingStream("{\"tokens\":[1,"u8.ToArray()), 200, "application/json")));

        Assert.Null(await new LocalTokenizer(refused, new FakeTimeProvider()).CountAsync(Text, ProviderProfile.LocalDefault, Ct));
        Assert.Null(await new LocalTokenizer(reset, new FakeTimeProvider()).CountAsync(Text, ProviderProfile.LocalDefault, Ct));
        Assert.Null(await new LocalTokenizer(cut, new FakeTimeProvider()).CountAsync(Text, ProviderProfile.LocalDefault, Ct));
        Assert.Null(await new LocalTokenizer(failing, new FakeTimeProvider()).CountAsync(Text, ProviderProfile.LocalDefault, Ct));
    }

    [Fact]
    public async Task No_answer_in_ten_seconds_is_no_count()
    {
        var time = new FakeTimeProvider();
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var silent = new ScriptedEgress(async (_, token) =>
        {
            var never = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (token.Register(() => never.TrySetCanceled(token)))
            {
                sent.TrySetResult();
                await never.Task;
            }

            throw new InvalidOperationException("never answered");
        });

        Task<int?> counting = new LocalTokenizer(silent, time).CountAsync(Text, ProviderProfile.LocalDefault, Ct);
        await sent.Task.WaitAsync(Ct);
        time.Advance(LocalTokenizer.Timeout - TimeSpan.FromMilliseconds(1));
        Assert.False(counting.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Null(await counting.WaitAsync(Ct));
        Assert.Equal(TimeSpan.FromSeconds(10), LocalTokenizer.Timeout);
    }

    [Fact]
    public async Task The_caller_s_cancellation_propagates()
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var egress = new ScriptedEgress(async (_, token) =>
        {
            await cancel.CancelAsync();
            token.ThrowIfCancellationRequested();
            throw new IOException("not reached");
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LocalTokenizer(egress, new FakeTimeProvider()).CountAsync(Text, ProviderProfile.LocalDefault, cancel.Token));
    }

    [Fact]
    public async Task A_remote_or_invalid_profile_is_never_asked()
    {
        var egress = ScriptedEgress.Serving(Encoding.UTF8.GetBytes("""{"tokens":[1]}"""), status: 200, contentType: "application/json");
        ProviderProfile[] never =
        [
            ProviderProfile.AnthropicDefault,
            ProviderProfile.LocalDefault with { Local = false, BaseUrl = new Uri("https://models.example.test") },
            ProviderProfile.LocalDefault with { Protocol = ProviderProtocol.Anthropic },
            ProviderProfile.LocalDefault with { Model = string.Empty },
        ];
        var tokenizer = new LocalTokenizer(egress, new FakeTimeProvider());

        foreach (ProviderProfile profile in never)
        {
            Assert.Null(await tokenizer.CountAsync(Text, profile, Ct));
        }

        Assert.Empty(egress.Sent);
        Assert.Throws<ArgumentNullException>(() => new LocalTokenizer(null!, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => new LocalTokenizer(egress, null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => tokenizer.CountAsync(null!, ProviderProfile.LocalDefault, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => tokenizer.CountAsync(Text, null!, Ct));
        Assert.Throws<ArgumentNullException>(() => LocalTokenizer.Body(null!));
    }
}
