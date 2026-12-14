using System.Runtime.CompilerServices;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Host.Images;
using Ag1.Security.Windows.Paths;
using Ag1.Testing.Manifest;
using Microsoft.Win32.SafeHandles;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>
/// Pictures a model shows (images out of 2026-12-05, rows D-P8-110 to D-P8-112): a file its answer names as a Markdown image, read from
/// the session's folder as it is when the answer is final and judged by its bytes; a data address; a model's own image; an MCP result's
/// image content. Each is kept in the blob store by its content, so it is shown the same after its file changed or went and after a
/// restart; each that cannot be shown is one sentence that says why. Nothing is fetched.
/// </summary>
public sealed class PictureKeeperTests : IDisposable
{
    /// <summary>A 1 by 1 lossy WebP.</summary>
    private const string WebP = "UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA";

    private const string Svg = "<?xml version=\"1.0\"?>\n<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"40\" height=\"30\"><rect width=\"40\" height=\"30\" fill=\"#08f\"/></svg>";

    private readonly string _root = TestManifest.CreateFolder("ag1s-pictures-");
    private readonly MemoryBlobs _blobs = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Each_kind_of_picture_is_known_by_its_bytes_not_its_name_and_kept_as_a_PNG_a_JPEG_or_its_SVG_text()
    {
        await WriteAsync("a.png", await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 40, 30));
        await WriteAsync("photo.txt", await ImageSamples.EncodeAsync(BitmapEncoder.JpegEncoderId, 64, 48));
        await WriteAsync("moving.gif", await ImageSamples.EncodeAsync(BitmapEncoder.GifEncoderId, 20, 10));
        await WriteAsync("old.bmp", await ImageSamples.EncodeAsync(BitmapEncoder.BmpEncoderId, 8, 8));
        await WriteAsync("tiny.webp", Convert.FromBase64String(WebP));
        await WriteAsync("drawing", Encoding.UTF8.GetBytes(Svg));
        await WriteAsync("fake.png", Encoding.UTF8.GetBytes("not a picture at all"));

        IReadOnlyList<AnswerImage> kept = await AnswerAsync("![a](a.png) ![b](photo.txt) ![c](moving.gif) ![d](old.bmp) ![e](tiny.webp) ![f](drawing) ![g](fake.png)");

        Assert.Equal(
            [("a.png", "image/png", 40, 30), ("photo.txt", "image/jpeg", 64, 48), ("moving.gif", "image/png", 20, 10), ("old.bmp", "image/png", 8, 8), ("drawing", "image/svg+xml", 0, 0)],
            kept.Where(static (_, n) => n is < 6 and not 4).Select(static image => (image.Target, image.MediaType!, image.Width, image.Height)));
        Assert.All(kept.Where(static (_, n) => n is < 6 and not 4), image => Assert.True(_blobs.Count > 0 && image.Problem is null && image.Digest is not null));

        // A WebP is known by its bytes, never refused as not a picture; Windows decodes it when this process can create its WebP decoder,
        // and without one it is said to be unreadable.
        Assert.Equal(
            await ImageSamples.WebpDecodesAsync(Convert.FromBase64String(WebP)) ? new AnswerImage("tiny.webp", kept[4].Digest, 1, 1, "image/png") : new AnswerImage("tiny.webp", Problem: AnswerPictureWords.Unreadable),
            kept[4]);
        Assert.Equal(Svg, Encoding.UTF8.GetString(_blobs.Read(Sha256Digest.Parse(kept[5].Digest!))));
        Assert.Equal(new AnswerImage("fake.png", Problem: AnswerPictureWords.NotImage), kept[6]);
    }

    [Fact]
    public async Task A_kept_picture_is_the_same_after_its_file_changed_or_went_and_reads_back_from_its_record_as_after_a_restart()
    {
        byte[] first = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 40, 30);
        await WriteAsync("out/chart.png", first);
        AnswerImage kept = Assert.Single(await AnswerAsync("Done: ![chart](out/chart.png)"));
        byte[] stored = _blobs.Read(Sha256Digest.Parse(kept.Digest!));

        await WriteAsync("out/chart.png", await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 80, 60));
        AnswerImage later = Assert.Single(await AnswerAsync("Again: ![chart](out/chart.png)"));
        File.Delete(Path.Combine(_root, "out", "chart.png"));
        AnswerImage gone = Assert.Single(await AnswerAsync("![chart](out/chart.png)"));

        // The record is in the response's stored events; a Host that starts again reads it from there and the picture from the blob store.
        byte[] events = ModelCodec.EncodeEvents([new TextDelta("Done: ![chart](out/chart.png)"), kept, new Stop(StopReason.EndTurn)]);
        ConversationImageBody body = Assert.Single(PictureBodies.Of(ModelCodec.DecodeEvents(events))!);
        ImageReadResultBody read = await new ImageReads(_blobs).ReadAsync(new ImageReadBody(new SessionId(1), body.Digest!.Value, 100, WithFile: true), Ct);

        Assert.Equal(stored, _blobs.Read(Sha256Digest.Parse(kept.Digest!)));
        Assert.NotEqual(kept.Digest, later.Digest, StringComparer.Ordinal);
        Assert.Equal((80, 60), (later.Width, later.Height));
        Assert.Equal(AnswerPictureWords.Missing, gone.Problem);
        Assert.Equal(("out/chart.png", 40, 30, "image/png"), (body.Target, body.Width, body.Height, body.MediaType));
        Assert.Equal((40, 30), (read.Width, read.Height));
        Assert.Equal(stored, Convert.FromBase64String(read.File!));
    }

    [Fact]
    public async Task A_file_outside_the_folder_a_missing_file_a_web_address_and_a_folder_not_granted_are_each_one_sentence()
    {
        string elsewhere = TestManifest.CreateFolder("ag1s-outside-");
        string outside = Path.Combine(elsewhere, "o.png");
        await File.WriteAllBytesAsync(outside, await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 4, 4), Ct);
        try
        {
            await WriteAsync("in.png", await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 4, 4));
            string inside = Path.Combine(_root, "in.png");
            IReadOnlyList<AnswerImage> kept = await AnswerAsync(
                $"![o]({outside.Replace('\\', '/')}) ![u](../x.png) ![m](none.png) ![w](https://example.com/a.png) ![i](<{inside}>) ![f](file:///{inside.Replace('\\', '/')})");

            Assert.Equal(AnswerPictureWords.Outside, kept[0].Problem);
            Assert.Equal(AnswerPictureWords.Outside, kept[1].Problem);
            Assert.Equal(AnswerPictureWords.Missing, kept[2].Problem);
            Assert.Equal(new AnswerImage("https://example.com/a.png", Problem: AnswerPictureWords.Web), kept[3]);
            Assert.Equal((4, 4, null), (kept[4].Width, kept[4].Height, kept[4].Problem));
            Assert.Equal((4, 4, null), (kept[5].Width, kept[5].Height, kept[5].Problem));
            Assert.Equal(AnswerPictureWords.NoFolder, Assert.Single(await new PictureKeeper(_blobs).AnswerAsync("![m](in.png)", grant: null, Ct)).Problem);
        }
        finally
        {
            Directory.Delete(elsewhere, recursive: true);
        }
    }

    [Fact]
    public async Task The_caps_hold_bytes_a_drawings_size_and_the_pictures_of_one_answer()
    {
        byte[] large = new byte[AnswerPictureWords.MaxFileBytes + 1];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(large, 0);
        await WriteAsync("large.png", large);
        await WriteAsync("big.svg", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\">" + new string(' ', AnswerPictureWords.MaxSvgBytes) + "</svg>"));
        await WriteAsync("p.png", await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 2, 2));
        await WriteAsync("huge.png", await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 3000, 2000));
        string many = string.Concat(Enumerable.Range(0, AnswerPictures.MostPerAnswer + 1).Select(static n => $"![p](p.png?{n}) "));

        IReadOnlyList<AnswerImage> capped = await AnswerAsync("![l](large.png) ![b](big.svg) ![h](huge.png)");
        IReadOnlyList<AnswerImage> counted = await AnswerAsync(many);

        Assert.Equal(AnswerPictureWords.TooLarge, capped[0].Problem);
        Assert.Equal(AnswerPictureWords.SvgTooLarge, capped[1].Problem);
        Assert.Equal((1600, 1066), (capped[2].Width, capped[2].Height));
        Assert.Equal(AnswerPictures.MostPerAnswer + 1, counted.Count);
        Assert.Equal(AnswerPictureWords.TooMany, counted[^1].Problem);
    }

    [Fact]
    public async Task A_data_address_is_kept_within_its_cap_and_one_that_is_not_a_picture_says_so()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 6, 5);
        string data = "data:image/png;base64," + Convert.ToBase64String(png);
        string notBase64 = "data:image/png;base64,AAAAA";
        string tooLong = "data:image/png;base64," + new string('A', AnswerPictures.MaxDataAddress);

        IReadOnlyList<AnswerImage> kept = await AnswerAsync($"![d]({data}) ![n]({notBase64}) ![t]({tooLong})");

        Assert.Equal((AnswerPictures.Key(data), 6, 5, "image/png"), (kept[0].Target, kept[0].Width, kept[0].Height, kept[0].MediaType));
        Assert.Equal(AnswerPictureWords.BadData, kept[1].Problem);
        Assert.Equal(AnswerPictureWords.DataTooLarge, kept[2].Problem);
    }

    [Fact]
    public async Task Before_the_answers_stop_its_pictures_are_put_in_its_events_and_a_models_own_image_stands_kept_in_its_place()
    {
        await WriteAsync("a.png", await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 4, 3));
        byte[] made = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 7, 7);
        var model = new Scripted(new TextDelta("Here: ![a]"), new TextDelta("(a.png)"), new ImageOutput("image/png", Convert.ToBase64String(made)), new Stop(StopReason.EndTurn));
        var shown = new ShownPictures(model, new PictureKeeper(_blobs), _ => Task.FromResult<WorkspaceGrant?>(Grant()));

        List<ModelEvent> events = [];
        await foreach (ModelEvent one in shown.StreamAsync(new ModelRequest("s", [], [], 10, ModelEffort.None), Profile(), Ct))
        {
            events.Add(one);
        }

        Assert.Equal(5, events.Count);
        Assert.Equal(new AnswerImage("model-image:1", Sha256Digest.Compute(_blobs.Read(Sha256Digest.Parse(((AnswerImage)events[2]).Digest!))).ToString(), 7, 7, "image/png"), events[2]);
        Assert.Equal(("a.png", 4, 3), (((AnswerImage)events[3]).Target, ((AnswerImage)events[3]).Width, ((AnswerImage)events[3]).Height));
        Assert.IsType<Stop>(events[4]);
        Assert.DoesNotContain(events, static one => one is ImageOutput);
    }

    [Fact]
    public async Task A_replayed_response_keeps_the_pictures_it_carries_and_none_are_kept_again()
    {
        await WriteAsync("a.png", await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 4, 3));
        var recorded = new AnswerImage("a.png", "sha256:" + new string('b', 64), 8, 6, "image/png");
        var shown = new ShownPictures(new Scripted(new TextDelta("![a](a.png)"), recorded, new Stop(StopReason.EndTurn)), new PictureKeeper(_blobs), _ => Task.FromResult<WorkspaceGrant?>(Grant()));

        List<ModelEvent> events = [];
        await foreach (ModelEvent one in shown.StreamAsync(new ModelRequest("s", [], [], 10, ModelEffort.None), Profile(), Ct))
        {
            events.Add(one);
        }

        Assert.Equal([new TextDelta("![a](a.png)"), recorded, new Stop(StopReason.EndTurn)], events);
        Assert.Equal(0, _blobs.Count);
    }

    [Fact]
    public async Task An_MCP_results_image_content_is_kept_by_its_bytes_and_text_or_a_wrong_kind_is_not()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 9, 4);
        string response = "{\"jsonrpc\":\"2.0\",\"id\":3,\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"plot\"},"
            + "{\"type\":\"image\",\"mimeType\":\"image/png\",\"data\":\"" + Convert.ToBase64String(png) + "\"},"
            + "{\"type\":\"image\",\"mimeType\":\"image/png\",\"data\":\"" + Convert.ToBase64String(Encoding.UTF8.GetBytes("text")) + "\"}]}}";
        _blobs.Put(Encoding.UTF8.GetBytes(response));
        _blobs.Put(Encoding.UTF8.GetBytes("{\"content\":[{\"type\":\"text\",\"text\":\"none\"}]}"));
        var pictures = new McpPictures(_blobs, new PictureKeeper(_blobs));

        IReadOnlyList<ConversationImageBody>? found = await pictures.OfAsync(Sha256Digest.Compute(Encoding.UTF8.GetBytes(response)), Ct);
        IReadOnlyList<ConversationImageBody>? none = await pictures.OfAsync(Sha256Digest.Compute("{\"content\":[{\"type\":\"text\",\"text\":\"none\"}]}"u8), Ct);

        Assert.NotNull(found);
        Assert.Equal(("mcp-image:1", 9, 4, "image/png", null), (found[0].Target, found[0].Width, found[0].Height, found[0].MediaType, found[0].Problem));
        Assert.Equal(new ConversationImageBody("mcp-image:2", Problem: AnswerPictureWords.NotImage), found[1]);
        Assert.Null(none);
    }

    [Fact]
    public async Task A_client_reads_a_kept_drawing_as_its_text_and_no_pixels()
    {
        AnswerImage kept = await new PictureKeeper(_blobs).KeepAsync("d.svg", Encoding.UTF8.GetBytes(Svg), Ct);

        ImageReadResultBody read = await new ImageReads(_blobs).ReadAsync(new ImageReadBody(new SessionId(1), Sha256Digest.Parse(kept.Digest!), 100, WithFile: true), Ct);

        Assert.Equal((0, 0, string.Empty, "image/svg+xml"), (read.Width, read.Height, read.Pixels, read.MediaType));
        Assert.Equal(Svg, Encoding.UTF8.GetString(Convert.FromBase64String(read.File!)));
    }

    [Theory]
    [InlineData("a/b.png", "a/b.png")]
    [InlineData(@".\a\b.png", "a/b.png")]
    [InlineData(@"C:\work\a\b.png", "a/b.png")]
    [InlineData("C:/WORK/a.png", "a.png")]
    [InlineData("file:///C:/work/a.png", "a.png")]
    [InlineData(@"C:\work2\a.png", null)]
    [InlineData(@"D:\work\a.png", null)]
    [InlineData(@"\\server\share\a.png", null)]
    [InlineData(@"\a.png", null)]
    [InlineData("C:a.png", null)]
    public void A_path_is_the_folders_only_below_its_root(string target, string? relative) =>
        Assert.Equal(relative, PictureKeeper.Relative(target, @"\\?\C:\work"));

    private async Task<IReadOnlyList<AnswerImage>> AnswerAsync(string answer) => await new PictureKeeper(_blobs).AnswerAsync(answer, Grant(), Ct);

    private async Task WriteAsync(string path, byte[] bytes)
    {
        string full = Path.Combine(_root, path.Replace('/', '\\'));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllBytesAsync(full, bytes, Ct);
    }

    private WorkspaceGrant Grant()
    {
        (ulong volume, UInt128 fileId) identity;
        using (SafeFileHandle root = NtFile.OpenDirectoryByPath(_root))
        {
            identity = NtFile.Identity(root);
        }

        return new WorkspaceGrant(new WorkspaceId(1), _root, identity.volume, identity.fileId, "S-1-15-3-1", "S-1-15-3-2", "profile", "D:");
    }

    private static ProviderProfile Profile() => ProviderProfile.AnthropicDefault;

    /// <summary>A model that answers with the events it was given.</summary>
    private sealed class Scripted(params ModelEvent[] events) : IModelProvider<ModelRequest, ModelEvent>
    {
        public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            foreach (ModelEvent one in events)
            {
                await Task.Yield();
                yield return one;
            }
        }
    }
}
