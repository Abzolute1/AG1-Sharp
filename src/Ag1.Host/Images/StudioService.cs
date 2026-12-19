using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Metering;

namespace Ag1.Host.Images;

/// <summary>
/// One image request at a time across chat tools and dedicated image models. No background
/// retry, provider fallback, automatic attachment, local file writes or remote storage lookup.
/// </summary>
internal sealed class StudioService(
    IEgressClient openAi,
    Func<string, IEgressClient> localFor,
    UsageLimitStore limits,
    TimeProvider time)
{
    // Reference conditioning and CPU offload can take longer than a cloud request.
    internal static readonly TimeSpan Deadline = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan CloudDeadline = TimeSpan.FromMinutes(5);
    private const int MaxResponse = 12 * 1024 * 1024;
    private int _running;

    internal void CheckImageCharges()
    {
        if (limits.Read() is not { SessionPicos: null, DayPicos: null })
        {
            throw new Ag1Exception(ErrorCodes.SpendLimitReached, "Image charges cannot be measured against your spend limits. Use local WebUI while limits are set. Nothing was sent.");
        }
    }

    public async Task<ImageCanvasBody> RenderAsync(ImageRenderBody request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string origin = StudioWire.Origin(request);
        bool local = request.Service is ImageStudio.Local;
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new Ag1Exception(ErrorCodes.ProviderCapacity, "An image is already being made. Wait for it to finish or cancel it first.");
        }

        try
        {
            using var timeout = new CancellationTokenSource(local ? Deadline : CloudDeadline, time);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            StudioEdit? edit = await StudioEdit.PrepareAsync(request, stop.Token).ConfigureAwait(false);
            if (!local)
            {
                CheckImageCharges();
            }

            stop.Token.ThrowIfCancellationRequested();
            IEgressClient client = local ? localFor(origin) : openAi;
            bool reference = local && edit is { Mask: null }
                && await LocalImageFeatures.ReferencesAsync(client, origin, time, stop.Token).ConfigureAwait(false);
            EgressRequest wire = StudioWire.Build(request, edit, reference);
            byte[] image = await RequestAsync(client, wire, local, reference, stop.Token).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            StudioPixels result = await StudioPixels.OutputAsync(image, request.Width, request.Height).ConfigureAwait(false);
            if (edit is not null)
            {
                result = await edit.FinishAsync(result, stop.Token).ConfigureAwait(false);
            }

            return await result.PreviewAsync(resized: false, stop.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new Ag1Exception(ErrorCodes.ProviderTimedOut, "The image request timed out. The provider may still finish it. AG1 did not retry.", error);
        }
        catch (Ag1Exception error) when (error.Code == ErrorCodes.SecretUnavailable)
        {
            throw new Ag1Exception(ErrorCodes.SecretUnavailable, "Add your OpenAI key in Settings, then Models. No image request was sent.", error);
        }
        catch (Ag1Exception error) when (error.Code == ErrorCodes.OfflineViolation)
        {
            throw new Ag1Exception(ErrorCodes.OfflineViolation, "Image generation is unavailable in offline mode. You can still open an image locally.", error);
        }
        catch (Exception error) when (error is IOException or HttpRequestException or Ag1Exception &&
            (error is not Ag1Exception failure || failure.Code == ErrorCodes.ProviderConnectFailed || failure.Code == ErrorCodes.ProviderUnavailable))
        {
            throw new Ag1Exception(ErrorCodes.ProviderConnectFailed, local
                ? "Start your local image server and check its port in Settings under Local models. AG1 did not retry."
                : "The connection to OpenAI ended. Check your account before trying again. AG1 did not retry.", error);
        }
        catch (Exception error) when (error is COMException or ArgumentException or InvalidOperationException)
        {
            throw new Ag1Exception(ErrorCodes.ProviderResponseMalformed, "The image could not be processed. Your original is unchanged.", error);
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private static async Task<byte[]> RequestAsync(IEgressClient client, EgressRequest request, bool local, bool reference, CancellationToken cancellationToken)
    {
        await using EgressResponse response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Status != 200)
        {
            throw response.Status switch
            {
                401 or 403 => new Ag1Exception(ErrorCodes.ProviderAuthentication, local
                    ? "The image server refused access. AG1 sends no credentials to local image servers."
                    : "OpenAI refused access. Check your saved key and permission to use this image model."),
                404 when reference => new Ag1Exception(ErrorCodes.ProviderRejected, "The local server advertised image references but has no editing endpoint. Check the server version. AG1 did not retry."),
                404 => new Ag1Exception(ErrorCodes.ProviderRejected, local
                    ? "The WebUI image API was not found on this port." : "Check the image model ID and access on your account."),
                429 => new Ag1Exception(ErrorCodes.ProviderCapacity, "The image provider is at its limit. Check usage before retrying."),
                _ => new Ag1Exception(ErrorCodes.ProviderRejected, $"The image provider declined the request (HTTP {response.Status}). Check the model, prompt, input and size."),
            };
        }

        byte[] raw = await ImageBytes.ReadAtMostAsync(response.Body, MaxResponse, cancellationToken).ConfigureAwait(false)
            ?? throw new Ag1Exception(ErrorCodes.ProviderResponseMalformed, "The image response exceeded 12 MB. Try a smaller size.");
        return StudioWire.Read(raw, local && !reference);
    }
}
