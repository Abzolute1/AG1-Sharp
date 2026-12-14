using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Providers.OpenAi;

/// <summary>
/// The model a local OpenAI-compatible server serves (plan revision 89, design notes C34): the first id of
/// <c>GET /v1/models</c>, which llama.cpp gives as the loaded model's name. Asked of a local or private profile only, through the egress
/// the profile's scope allows, bounded by <see cref="Timeout"/> and <see cref="MaxBody"/>; null whenever the server
/// does not answer plainly. It is shown, never trusted: nothing the Host decides reads it.
/// </summary>
public sealed class ServedModel(IEgressClient egress, TimeProvider time)
{
    /// <summary>The longest the server is waited for.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>The largest answer read.</summary>
    public const int MaxBody = 64 * 1024;

    /// <summary>The longest id kept.</summary>
    public const int MaxId = 200;

    private readonly IEgressClient _egress = egress ?? throw new ArgumentNullException(nameof(egress));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>The id <paramref name="profile"/>'s server reports, or null.</summary>
    public async Task<string?> AskAsync(ProviderProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (!profile.SelfHosted || profile.Protocol != ProviderProtocol.OpenAiCompat || profile.Check() is not null)
        {
            return null;
        }

        var request = new EgressRequest("GET", OpenAiRequest.Endpoint(profile, "/v1/models"), [], [], Body: null, EgressScope.Of(profile));
        using var timer = new CancellationTokenSource(Timeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);
        try
        {
            EgressResponse response = await _egress.SendAsync(request, linked.Token).ConfigureAwait(false);
            await using (response.ConfigureAwait(false))
            {
                return response.Status == 200 && await ReadAsync(response.Body, linked.Token).ConfigureAwait(false) is { } body ? IdOf(body) : null;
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

    /// <summary>The first model's id in an OpenAI-style list (<c>{"data":[{"id":…}]}</c>), printable and at most <see cref="MaxId"/> characters; else null.</summary>
    public static string? IdOf(ReadOnlySpan<byte> body)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body.ToArray());
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("data", out JsonElement data)
                || data.ValueKind != JsonValueKind.Array
                || data.GetArrayLength() == 0
                || !data[0].TryGetProperty("id", out JsonElement id)
                || id.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            string text = id.GetString() ?? string.Empty;
            return text.Length is > 0 and <= MaxId && text.All(static c => c is >= ' ' and <= '~') ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The whole answer, or null when it is larger than <see cref="MaxBody"/>.</summary>
    internal static async Task<byte[]?> ReadAsync(Stream body, CancellationToken cancellationToken)
    {
        var read = new ArrayBufferWriter<byte>();
        byte[] chunk = new byte[16 * 1024];
        int got;
        while ((got = await body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (read.WrittenCount + (long)got > MaxBody)
            {
                return null;
            }

            read.Write(chunk.AsSpan(0, got));
        }

        return read.WrittenSpan.ToArray();
    }
}
