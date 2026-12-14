using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.GitHub;

/// <summary>
/// GitHub's device sign-in made by the Host itself (OAuth 2.0 device authorization, 2026-12-03), for AG1 Sharp's own GitHub App (or
/// an OAuth app) named by its client id, with no client secret: the Host asks <c>github.com</c> for a code, the owner enters it on GitHub's page and approves, and the Host asks again,
/// no more often than GitHub says, until GitHub issues the token. Every request goes through the Host's one egress to
/// <c>https://github.com</c> alone; the device code never leaves the Host's memory.
/// </summary>
internal sealed class GitHubDeviceFlow : GitHubFlow
{
    /// <summary>GitHub's origin for the sign-in.</summary>
    public const string Origin = "https://github.com";

    /// <summary>What the token is asked to allow: the owner's repositories with their issues, pull requests and checks, and organisations to list.</summary>
    public const string Scopes = "repo read:org";

    /// <summary>The most bytes of GitHub's answer to the sign-in that are read.</summary>
    private const int MaxAnswer = 64 * 1024;

    private static readonly EgressScope Scope = new([Origin], Local: false);

    private readonly IEgressClient _egress;
    private readonly TimeProvider _time;
    private readonly string _clientId;
    private readonly string _deviceCode;
    private DateTimeOffset _next;

    private GitHubDeviceFlow(IEgressClient egress, TimeProvider time, string clientId, string deviceCode)
    {
        _egress = egress;
        _time = time;
        _clientId = clientId;
        _deviceCode = deviceCode;
    }

    /// <inheritdoc/>
    public override string Way => Contracts.Ipc.GitHubWays.Device;

    /// <summary>Asks GitHub for a code for <paramref name="clientId"/>'s app.</summary>
    /// <exception cref="Ag1Exception">GitHub could not be reached or refused the app.</exception>
    public static async Task<GitHubDeviceFlow> StartAsync(string id, IEgressClient egress, TimeProvider time, string clientId, CancellationToken cancellationToken)
    {
        using JsonDocument answer = await SendAsync(egress, "/login/device/code", Encoding.ASCII.GetBytes($"client_id={Uri.EscapeDataString(clientId)}&scope={Uri.EscapeDataString(Scopes)}"), cancellationToken).ConfigureAwait(false);
        JsonElement root = answer.RootElement;
        string deviceCode = Text(root, "device_code") ?? throw Failed(Text(root, "error_description") ?? "GitHub did not give a code; the app's client id may be wrong.");
        string code = Text(root, "user_code") is { Length: <= 16 } user && user.All(static c => char.IsAsciiLetterOrDigit(c) || c == '-') ? user : throw Failed("GitHub's code could not be read.");
        int expires = root.TryGetProperty("expires_in", out JsonElement lasting) && lasting.TryGetInt32(out int seconds) ? seconds : 900;
        int interval = root.TryGetProperty("interval", out JsonElement every) && every.TryGetInt32(out int wait) ? Math.Clamp(wait, 1, 60) : 5;
        DateTimeOffset now = time.GetUtcNow();
        return new GitHubDeviceFlow(egress, time, clientId, deviceCode)
        {
            Id = id,
            Code = code,
            ExpiresAt = now.AddSeconds(Math.Clamp(expires, 60, 3600)),
            IntervalSeconds = interval,
            _next = now.AddSeconds(interval),
        };
    }

    /// <inheritdoc/>
    public override async Task<GitHubFlowStep> PollAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = _time.GetUtcNow();
        if (now >= ExpiresAt)
        {
            return new GitHubFlowStep("expired", "The code expired before it was approved on GitHub. Start again for a new one.");
        }

        if (now < _next)
        {
            return Waiting();
        }

        _next = now.AddSeconds(IntervalSeconds);
        using JsonDocument answer = await SendAsync(_egress, "/login/oauth/access_token", Encoding.ASCII.GetBytes($"client_id={Uri.EscapeDataString(_clientId)}&device_code={Uri.EscapeDataString(_deviceCode)}&grant_type={Uri.EscapeDataString("urn:ietf:params:oauth:grant-type:device_code")}"), cancellationToken).ConfigureAwait(false);
        JsonElement root = answer.RootElement;
        if (Issued(root) is { } issued)
        {
            return issued;
        }

        switch (Text(root, "error"))
        {
            case "authorization_pending":
                return Waiting();
            case "slow_down":
                // GitHub adds five seconds to the interval and says the new one; never ask sooner than either.
                IntervalSeconds = Math.Min(Math.Max(IntervalSeconds + 5, root.TryGetProperty("interval", out JsonElement given) && given.TryGetInt32(out int told) ? told : 0), 60);
                _next = now.AddSeconds(IntervalSeconds);
                return Waiting();
            case "expired_token":
                return new GitHubFlowStep("expired", "The code expired before it was approved on GitHub. Start again for a new one.");
            case "access_denied":
                return GitHubFlowStep.Failed("The sign-in was cancelled on GitHub. Nothing was connected.");
            default:
                return GitHubFlowStep.Failed("GitHub refused the sign-in: " + (Text(root, "error_description") ?? Text(root, "error") ?? "it gave no reason") + ".");
        }
    }

    /// <summary>
    /// The tokens in GitHub's answer to a sign-in or a refresh, once: the access token, and for an expiring sign-in (AG1 Sharp's app, or an
    /// OAuth app with expiring tokens) the refresh token and how long each lasts; null when the answer holds no token.
    /// </summary>
    public static GitHubFlowStep? Issued(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("access_token", out JsonElement token) || token.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        return new GitHubFlowStep("connected", "Connected.", token.GetString()!.ToCharArray())
        {
            Refresh = Text(root, "refresh_token") is { Length: > 0 } refresh ? refresh.ToCharArray() : null,
            AccessSeconds = Seconds(root, "expires_in"),
            RefreshSeconds = Seconds(root, "refresh_token_expires_in"),
        };
    }

    /// <summary>Posts a form to GitHub's sign-in and reads its JSON answer.</summary>
    /// <exception cref="Ag1Exception">GitHub could not be reached, answered other than 200, or not in JSON.</exception>
    public static Task<JsonDocument> PostAsync(IEgressClient egress, string path, byte[] form, CancellationToken cancellationToken) => SendAsync(egress, path, form, cancellationToken);

    private static int? Seconds(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.TryGetInt32(out int seconds) && seconds > 0 ? seconds : null;

    private GitHubFlowStep Waiting() =>
        GitHubFlowStep.Waiting($"Enter the code {Code} on GitHub's page and approve AG1 Sharp. This updates by itself once you have.");

    private static async Task<JsonDocument> SendAsync(IEgressClient egress, string path, byte[] form, CancellationToken cancellationToken)
    {
        var request = new EgressRequest(
            "POST",
            new Uri(Origin + path),
            [new("Accept", "application/json"), new("Content-Type", "application/x-www-form-urlencoded")],
            [],
            form,
            Scope);
        EgressResponse response = await egress.SendAsync(request, cancellationToken).ConfigureAwait(false);
        await using (response.ConfigureAwait(false))
        {
            using var kept = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            int read;
            while ((read = await response.Body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0 && kept.Length <= MaxAnswer)
            {
                await kept.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            if (response.Status != 200 || kept.Length > MaxAnswer)
            {
                throw Failed(string.Create(CultureInfo.InvariantCulture, $"GitHub answered {response.Status} to the sign-in."));
            }

            try
            {
                return JsonDocument.Parse(kept.ToArray());
            }
            catch (JsonException)
            {
                throw Failed("GitHub's answer to the sign-in could not be read.");
            }
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Ag1Exception Failed(string why) => new(ErrorCodes.GitHubConnectFailed, why);
}
