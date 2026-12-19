using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.Host.Images;

/// <summary>Read the selected local model's current capabilities before sharing a photo. Only the boolean is used.</summary>
internal static class LocalImageFeatures
{
    internal const string Path = "/sdcpp/v1/capabilities";

    // Keep the original words and leave the transcript alone. With no selection, a reference
    // model needs an explicit reminder that the rest of the picture should remain intact.
    internal static string EditPrompt(string prompt)
    {
        const string preserve = "Change only what was requested. Preserve all other details of the original picture, including the subject’s identity, unaffected clothing, pose, framing, lighting and background.";
        return prompt.Length + preserve.Length + 2 > ImageStudio.MaxPrompt || prompt.EndsWith(preserve, StringComparison.Ordinal)
            ? prompt : prompt + "\n\n" + preserve;
    }

    public static async Task<bool> ReferencesAsync(IEgressClient client, string origin, TimeProvider time, CancellationToken cancellationToken)
    {
        var probe = new EgressRequest("GET", new Uri(origin + Path), [new("Accept", "application/json")], [], null, new EgressScope([origin], Local: true));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10), time);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            await using EgressResponse reply = await client.SendAsync(probe, stop.Token).ConfigureAwait(false);
            if (reply.Status is 404 or 405 or 501)
            {
                // Standard WebUI supports init_images but has no sd-server capabilities endpoint.
                return false;
            }

            if (reply.Status != 200)
            {
                throw new Ag1Exception(ErrorCodes.ProviderRejected, "Check the local image server in Settings. AG1 couldn’t read its editing capabilities. No photo was sent.");
            }

            byte[]? body = await ImageBytes.ReadAtMostAsync(reply.Body, 128 * 1024, stop.Token).ConfigureAwait(false);
            return body is not null && HasReferences(body);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new Ag1Exception(ErrorCodes.ProviderTimedOut, "The local image server did not answer. No photo was sent.", error);
        }
    }

    internal static bool HasReferences(ReadOnlyMemory<byte> body)
    {
        try
        {
            using JsonDocument info = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
            return info.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("features_by_mode", out var modes) && modes.ValueKind == JsonValueKind.Object
                && modes.TryGetProperty("img_gen", out var images) && images.ValueKind == JsonValueKind.Object
                && images.TryGetProperty("ref_images", out var enabled) && enabled.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            // A WebUI front end may answer an unknown path with HTML.
            return false;
        }
    }
}
