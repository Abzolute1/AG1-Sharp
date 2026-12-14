using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.OpenAi;

/// <summary>
/// The context window a local llama.cpp server was started with (plan revision 121, design notes C20): the
/// <c>n_ctx</c> of <c>GET /props</c>, under <c>default_generation_settings</c> or at the top. Asked of a local or private (audit
/// 2026-12-02, P1) OpenAI-compatible profile only, through the egress the profile's scope allows, bounded as <see cref="ServedModel"/> is; null
/// whenever the server does not answer plainly or names a window outside <see cref="ProviderProfile"/>'s bounds. It can only
/// narrow a session's window, never widen it.
/// </summary>
public sealed class ServedWindow(IEgressClient egress, TimeProvider time)
{
    private readonly IEgressClient _egress = egress ?? throw new ArgumentNullException(nameof(egress));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>The window <paramref name="profile"/>'s server reports, in tokens, or null.</summary>
    public async Task<int?> AskAsync(ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.SelfHosted || profile.Protocol != ProviderProtocol.OpenAiCompat || profile.Check() is not null)
        {
            return null;
        }

        var request = new EgressRequest("GET", OpenAiRequest.Endpoint(profile, "/props"), [], [], Body: null, EgressScope.Of(profile));
        using var timer = new CancellationTokenSource(ServedModel.Timeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            EgressResponse response = await _egress.SendAsync(request, linked.Token).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                return response.Status == 200 && await ServedModel.ReadAsync(response.Body, linked.Token).ConfigureAwait(false) is { } body ? WindowOf(body) : null;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Ag1Exception)
        {
            return null;
        }
        catch (IOException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    /// <summary>The <c>n_ctx</c> of a <c>/props</c> answer, within a profile's bounds; else null.</summary>
    public static int? WindowOf(ReadOnlySpan<byte> body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body.ToArray());
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            JsonElement settings = root.TryGetProperty("default_generation_settings", out JsonElement nested) && nested.ValueKind == JsonValueKind.Object ? nested : root;
            return settings.TryGetProperty("n_ctx", out JsonElement window) && window.ValueKind == JsonValueKind.Number && window.TryGetInt32(out int tokens)
                && tokens is >= ProviderProfile.MinContextWindow and <= ProviderProfile.MaxContextWindow
                ? tokens
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
