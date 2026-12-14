using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Host.Images;
using Ag1.Providers.Anthropic;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>
/// Images a user attaches (images of 2026-12-04, D-P8-75), through Windows' own decoder: each is stored once as given and once as sent,
/// scaled into the limits and encoded again; refusals are one sentence each. Just before a request leaves, a model that sees is given the
/// bytes, and a model that cannot see, also after a switch mid-conversation, is given the stated placeholder. A client reads an image as
/// pixels the Host decoded.
/// </summary>
public sealed class ImageIntakeTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(AttachedImage Image, MemoryBlobs Blobs)> AttachAsync(byte[] file, string name = "shot.png")
    {
        var blobs = new MemoryBlobs();
        using var open = new MemoryStream(file, writable: false);
        string line = await new PromptImages(blobs).LineAsync(open, name, Ct);
        (string text, IReadOnlyList<AttachedImage> images) = AttachedImageBlocks.Split("Look.\n\n" + line);
        Assert.Equal("Look.", text);
        return (Assert.Single(images), blobs);
    }

    [Fact]
    public async Task A_PNG_within_the_limits_is_sent_at_its_own_size_and_stored_once_as_given_and_once_as_sent()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 40, 30);

        (AttachedImage attached, MemoryBlobs blobs) = await AttachAsync(png);

        Assert.Equal(("shot.png", "image/png", 40, 30), (attached.Image.Name, attached.Image.MediaType, attached.Image.Width, attached.Image.Height));
        Assert.Equal(png, blobs.Read(attached.Original));
        Assert.Equal("image/png", ImageBytesKind(blobs.Read(attached.Image.Digest)));
        Assert.Equal(2, blobs.Count);
        using var again = new MemoryStream(png, writable: false);
        _ = await new PromptImages(blobs).LineAsync(again, "shot.png", Ct);
        Assert.Equal(2, blobs.Count);
    }

    [Fact]
    public async Task A_large_image_is_scaled_into_the_limits_keeping_its_shape_and_its_original_is_kept()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 3000, 2000);

        (AttachedImage attached, MemoryBlobs blobs) = await AttachAsync(png);

        Assert.Equal(ImageLimits.Fitted(3000, 2000), (attached.Image.Width, attached.Image.Height));
        Assert.True(attached.Image.Width <= ImageLimits.MaxSide && (long)attached.Image.Width * attached.Image.Height <= ImageLimits.MaxPixels);
        Assert.Equal(png, blobs.Read(attached.Original));
        Assert.True(blobs.Read(attached.Image.Digest).Length <= ImageLimits.MaxSentBytes);
    }

    [Fact]
    public async Task A_JPEG_goes_as_a_JPEG_and_a_GIF_goes_as_a_PNG()
    {
        (AttachedImage jpeg, _) = await AttachAsync(await ImageSamples.EncodeAsync(BitmapEncoder.JpegEncoderId, 64, 48), "photo.jpg");
        (AttachedImage gif, MemoryBlobs blobs) = await AttachAsync(await ImageSamples.EncodeAsync(BitmapEncoder.GifEncoderId, 64, 48), "moving.gif");

        Assert.Equal("image/jpeg", jpeg.Image.MediaType);
        Assert.Equal("image/png", gif.Image.MediaType);
        Assert.Equal("image/png", ImageBytesKind(blobs.Read(gif.Image.Digest)));
    }

    [Fact]
    public async Task A_file_that_is_too_large_or_only_looks_like_an_image_is_refused_in_one_sentence()
    {
        byte[] huge = new byte[ImageLimits.MaxSourceBytes + 1];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(huge, 0);
        byte[] fake = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. Encoding.ASCII.GetBytes("not really a picture at all")];
        var images = new PromptImages(new MemoryBlobs());

        using var big = new MemoryStream(huge, writable: false);
        Ag1Exception tooLarge = await Assert.ThrowsAsync<Ag1Exception>(() => images.LineAsync(big, "huge.png", Ct));
        using var pretend = new MemoryStream(fake, writable: false);
        Ag1Exception unreadable = await Assert.ThrowsAsync<Ag1Exception>(() => images.LineAsync(pretend, "fake.png", Ct));

        Assert.Equal("huge.png is larger than 20 MB, the most an attached image may be.", tooLarge.Message);
        Assert.Equal("fake.png could not be read as an image.", unreadable.Message);
        Assert.Equal("A message takes at most 8 images.", ImageWords.TooMany);
        Assert.Equal("Local 7B cannot see images. Remove them, or choose a model that can.", ImageWords.CannotSee("Local 7B"));
    }

    [Fact]
    public async Task A_model_that_sees_is_sent_the_bytes_and_after_a_switch_a_model_that_cannot_is_sent_the_placeholder()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 40, 30);
        (AttachedImage attached, MemoryBlobs blobs) = await AttachAsync(png);
        var request = new ModelRequest("system", [new UserMessage("Look.", [attached.Image]), new TailMessage("state")], [], 1_000, ModelEffort.None);
        ProviderProfile seeing = ProviderProfile.AnthropicDefault;
        ProviderProfile blind = ProviderProfile.AnthropicDefault with { Id = "blind" };
        var inner = new Capturing();
        var feed = new ImageFeed(inner, blobs, profile => !string.Equals(profile.Id, "blind", StringComparison.Ordinal));

        await foreach (ModelEvent _ in feed.StreamAsync(request, seeing, Ct))
        {
        }

        string sent = Encoding.UTF8.GetString(AnthropicRequest.Body(inner.Last!, seeing));
        await foreach (ModelEvent _ in feed.StreamAsync(request, blind, Ct))
        {
        }

        string switched = Encoding.UTF8.GetString(AnthropicRequest.Body(inner.Last!, blind));
        Assert.Contains(Convert.ToBase64String(blobs.Read(attached.Image.Digest)), sent, StringComparison.Ordinal);
        Assert.DoesNotContain("\"type\":\"image\"", switched, StringComparison.Ordinal);
        Assert.Contains("[An image was attached here (shot.png, 40x30 pixels). The model answering now cannot see images, so it is left out.]", switched, StringComparison.Ordinal);
        Assert.True(((UserMessage)request.Messages[0]).Images![0].Bytes().IsEmpty, "the request the Kernel holds never gets the bytes");
    }

    [Fact]
    public async Task An_image_whose_blob_is_missing_or_not_the_kind_it_names_goes_as_its_placeholder()
    {
        var blobs = new MemoryBlobs();
        byte[] notPng = Encoding.ASCII.GetBytes("plain text");
        blobs.Put(notPng);
        var missing = new ImagePart("gone.png", "image/png", Sha256Digest.Compute([9, 9, 9]), 10, 10);
        var wrong = new ImagePart("wrong.png", "image/png", Sha256Digest.Compute(notPng), 10, 10);
        var feed = new ImageFeed(new Capturing(), blobs, static _ => true);

        ModelRequest fed = await feed.FeedAsync(new ModelRequest("s", [new UserMessage("x", [missing, wrong])], [], 10, ModelEffort.None), sees: true, Ct);

        Assert.All(((UserMessage)fed.Messages[0]).Images!, static image => Assert.True(image.Bytes().IsEmpty));
    }

    [Fact]
    public async Task A_client_reads_an_image_as_pixels_the_Host_decoded_scaled_to_fit_and_its_file_on_request()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 400, 200);
        (AttachedImage attached, MemoryBlobs blobs) = await AttachAsync(png);
        var reads = new ImageReads(blobs);

        ImageReadResultBody shown = await reads.ReadAsync(new ImageReadBody(new SessionId(1), attached.Image.Digest, 100, WithFile: true), Ct);
        Ag1Exception gone = await Assert.ThrowsAsync<Ag1Exception>(() => reads.ReadAsync(new ImageReadBody(new SessionId(1), Sha256Digest.Compute([1]), 100), Ct));

        Assert.Equal((100, 50), (shown.Width, shown.Height));
        Assert.Equal(100 * 50 * 4, Convert.FromBase64String(shown.Pixels).Length);
        Assert.Equal(blobs.Read(attached.Image.Digest), Convert.FromBase64String(shown.File!));
        Assert.Equal(ErrorCodes.EntityNotFound, gone.Code);
    }

    private static string? ImageBytesKind(byte[] bytes) =>
        bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png" : bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg" : null;

    /// <summary>A model that keeps the last request it was sent and answers nothing.</summary>
    private sealed class Capturing : IModelProvider<ModelRequest, ModelEvent>
    {
        public ModelRequest? Last { get; private set; }

        public IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, CancellationToken cancellationToken)
        {
            Last = request;
            return AsyncEnumerable.Empty<ModelEvent>();
        }
    }
}
