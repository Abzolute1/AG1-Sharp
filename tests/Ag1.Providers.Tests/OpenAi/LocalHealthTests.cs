using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Providers.OpenAi;
using Ag1.Testing.Providers;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Providers.Tests.OpenAi;

/// <summary>
/// The local profile's health probe (design spec P5.4 contract 7, AS-11; plan revision 63,
/// design notes C5): one <c>GET /health</c> on loopback, its answer read by status alone,
/// an absent endpoint tolerated, no connection or no answer in 10 s unreachable, and a refusal by policy never hidden.
/// </summary>
public sealed class LocalHealthTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(200, LocalHealthState.Ready)]
    [InlineData(503, LocalHealthState.Loading)]
    [InlineData(404, LocalHealthState.Absent)]
    [InlineData(405, LocalHealthState.Absent)]
    [InlineData(501, LocalHealthState.Absent)]
    [InlineData(500, LocalHealthState.Failing)]
    [InlineData(401, LocalHealthState.Failing)]
    public async Task The_answer_is_read_by_its_status_alone(int status, LocalHealthState state)
    {
        using var body = new WatchedBody("""{"status":"ok"}"""u8.ToArray());
        var egress = new ScriptedEgress((_, _) => Task.FromResult(ScriptedEgress.Response(body, status, "application/json")));

        LocalHealthReport report = await LocalHealth.ProbeAsync(egress, ProviderProfile.LocalDefault, new FakeTimeProvider(), Ct);

        Assert.Equal(new LocalHealthReport(state, status), report);
        EgressRequest sent = Assert.Single(egress.Sent);
        Assert.Equal(("GET", "http://127.0.0.1:8080/health", (ReadOnlyMemory<byte>?)null), (sent.Method, sent.Uri.AbsoluteUri, sent.Body));
        Assert.Empty(sent.SecretHeaders);
        Assert.True(sent.Scope.Local);
        Assert.Equal(0, body.Reads);
        Assert.True(body.Disposed);
    }

    [Fact]
    public async Task No_connection_no_transfer_or_no_answer_in_ten_seconds_is_unreachable()
    {
        var connect = new ScriptedEgress((_, _) => throw new Ag1Exception(ErrorCodes.ProviderConnectFailed, "refused"));
        var transfer = new ScriptedEgress((_, _) => throw new Ag1Exception(ErrorCodes.ProviderTransferFailed, "reset"));
        var reset = new ScriptedEgress((_, _) => throw new IOException("reset"));
        var unreachable = new LocalHealthReport(LocalHealthState.Unreachable, Status: null);

        Assert.Equal(unreachable, await LocalHealth.ProbeAsync(connect, ProviderProfile.LocalDefault, new FakeTimeProvider(), Ct));
        Assert.Equal(unreachable, await LocalHealth.ProbeAsync(transfer, ProviderProfile.LocalDefault, new FakeTimeProvider(), Ct));
        Assert.Equal(unreachable, await LocalHealth.ProbeAsync(reset, ProviderProfile.LocalDefault, new FakeTimeProvider(), Ct));

        // A server that accepts and never answers: unreachable at ten seconds of fake time, not before.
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
        Task<LocalHealthReport> probing = LocalHealth.ProbeAsync(silent, ProviderProfile.LocalDefault, time, Ct);
        await sent.Task.WaitAsync(Ct);
        time.Advance(LocalHealth.Timeout - TimeSpan.FromMilliseconds(1));
        Assert.False(probing.IsCompleted);
        time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(unreachable, await probing.WaitAsync(Ct));
        Assert.Equal(TimeSpan.FromSeconds(10), LocalHealth.Timeout);
    }

    [Theory]
    [InlineData("AG1-PRV-008")]
    [InlineData("AG1-PRV-011")]
    [InlineData("AG1-PRV-012")]
    public async Task A_refusal_by_policy_is_not_hidden_as_unreachable(string code)
    {
        ErrorCode refusal = code switch
        {
            "AG1-PRV-008" => ErrorCodes.OfflineViolation,
            "AG1-PRV-011" => ErrorCodes.ProviderOriginRefused,
            _ => ErrorCodes.ProviderAddressRefused,
        };
        var egress = new ScriptedEgress((_, _) => throw new Ag1Exception(refusal, "refused"));

        Ag1Exception thrown = await Assert.ThrowsAsync<Ag1Exception>(() => LocalHealth.ProbeAsync(egress, ProviderProfile.LocalDefault, new FakeTimeProvider(), Ct));

        Assert.Equal(refusal, thrown.Code);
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

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LocalHealth.ProbeAsync(egress, ProviderProfile.LocalDefault, new FakeTimeProvider(), cancel.Token));
    }

    [Fact]
    public async Task Only_a_valid_local_openai_compatible_profile_is_probed()
    {
        var egress = ScriptedEgress.Serving([], status: 200);
        ProviderProfile[] refused =
        [
            ProviderProfile.AnthropicDefault,
            ProviderProfile.LocalDefault with { Local = false, BaseUrl = new Uri("https://models.example.test") },
            ProviderProfile.LocalDefault with { Protocol = ProviderProtocol.Anthropic },
            ProviderProfile.LocalDefault with { Model = string.Empty },
        ];

        foreach (ProviderProfile profile in refused)
        {
            Ag1Exception thrown = await Assert.ThrowsAsync<Ag1Exception>(() => LocalHealth.ProbeAsync(egress, profile, new FakeTimeProvider(), Ct));
            Assert.Equal(ErrorCodes.ProviderProfileInvalid, thrown.Code);
        }

        Assert.Empty(egress.Sent);
        await Assert.ThrowsAsync<ArgumentNullException>(() => LocalHealth.ProbeAsync(null!, ProviderProfile.LocalDefault, TimeProvider.System, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => LocalHealth.ProbeAsync(egress, null!, TimeProvider.System, Ct));
        await Assert.ThrowsAsync<ArgumentNullException>(() => LocalHealth.ProbeAsync(egress, ProviderProfile.LocalDefault, null!, Ct));
    }

    /// <summary>A body that counts its reads and knows whether it was disposed.</summary>
    private sealed class WatchedBody(byte[] bytes) : MemoryStream(bytes)
    {
        public int Reads { get; private set; }

        public bool Disposed { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads++;
            return base.Read(buffer, offset, count);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reads++;
            return base.ReadAsync(buffer, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }
    }
}
