using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Primitives;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools.Web;

/// <summary>
/// Downloads one small raster image through the Host's egress channel and saves it atomically under the workspace.
/// The shell never receives network access: this is a recorded, bounded, content-checked bridge for project assets.
/// </summary>
internal sealed class WebDownloadTool : ITool
{
    /// <summary>The most bytes an image asset may contain.</summary>
    public const int MaxImageBytes = 8 * 1024 * 1024;

    private const int MaxRedirects = 5;
    private static readonly EgressHeaderBody[] Headers = [new("Accept", "image/jpeg, image/png, image/webp;q=0.9, image/*;q=0.1")];

    public string Name => ToolNames.WebDownload;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        WebDownloadArguments call = ToolJson.ReadArguments<WebDownloadArguments>(arguments.Span);
        if (!ExpectedDigest.TryParse(call.ExpectedSha256, out Sha256Digest? expected))
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, "expectedSha256 is 64 lowercase hex digits (the sha256 read returned) or the word absent for a new file.");
        }

        byte[]? current = FileChange.ReadCurrent(context.Workspace, call.Path);
        Sha256Digest? found = current is null ? null : Sha256Digest.Compute(current);
        JsonElement pending = ToolJson.WriteData(new WebDownloadData(call.Address, call.Address, FileChange.Display(call.Path), 0, string.Empty, []));
        if (found != expected)
        {
            return FileChange.Conflict(call.Path, found, expected, pending);
        }

        WebEgress.ChannelOf(context);
        var asked = new Uri(call.Address, UriKind.Absolute);
        string origin = EgressDestination.OriginOf(call.Address) ?? string.Empty;
        Uri address = asked;
        for (int hop = 0; ; hop++)
        {
            (EgressFetchResultBody result, byte[] body) = await WebEgress.FetchAsync(context, "GET", address.AbsoluteUri, Headers, MaxImageBytes, null, cancellationToken).ConfigureAwait(false);
            if (result.Status is >= 300 and < 400 && WebEgress.Header(result, "Location") is { } location)
            {
                if (!Uri.TryCreate(address, location, out Uri? next))
                {
                    throw new ToolException(ErrorCodes.WebPageRefused, $"{address.Host} answered with a redirect that leads nowhere. Use the direct image URL instead.");
                }

                if (!string.Equals(EgressDestination.OriginOf(next.AbsoluteUri), origin, StringComparison.Ordinal))
                {
                    throw new ToolException(ErrorCodes.WebPageRefused, $"{address.Host} redirects to {next.Host}, a different site. Use the final direct image URL instead.");
                }

                if (hop == MaxRedirects)
                {
                    throw new ToolException(ErrorCodes.WebPageRefused, string.Create(CultureInfo.InvariantCulture, $"{address.Host} redirected more than {MaxRedirects} times. Use another image source."));
                }

                address = next;
                continue;
            }

            if (result.Status is < 200 or >= 300)
            {
                throw new ToolException(ErrorCodes.WebPageRefused, WebFetchTool.Refused(result.Status, address.Host));
            }

            string media = (WebEgress.Header(result, "Content-Type")?.Split(';')[0].Trim().ToLowerInvariant()) ?? string.Empty;
            if (!IsAccepted(media) || !LooksLike(media, body))
            {
                throw new ToolException(ErrorCodes.WebPageNotText, $"{address.Host} did not provide a JPEG, PNG or WebP image. Its reported type is {Display(media)}; choose the direct image URL from another source.");
            }

            if (result.Truncated)
            {
                throw new ToolException(ErrorCodes.WebPageRefused, $"{address.Host} sent an image larger than {MaxImageBytes / (1024 * 1024)} MiB. Choose a smaller rendition.");
            }

            var data = new WebDownloadData(call.Address, address.AbsoluteUri, FileChange.Display(call.Path), body.Length, media, WebEgress.Sources([(address.AbsoluteUri, address.Host)]));
            string diff = string.Create(CultureInfo.InvariantCulture, $"downloaded {body.Length} bytes of {media} from {address.AbsoluteUri} into {FileChange.Display(call.Path)}\\n");
            return await FileChange.ApplyAsync(context, call.Path, current, body, diff, preview: false, ToolJson.WriteData(data), cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsAccepted(string media) => media is "image/jpeg" or "image/png" or "image/webp";

    private static bool LooksLike(string media, ReadOnlySpan<byte> bytes) => media switch
    {
        "image/jpeg" => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
        "image/png" => bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A,
        "image/webp" => bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F'
            && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P',
        _ => false,
    };

    private static string Display(string media) => media.Length == 0 ? "no Content-Type" : media;
}
