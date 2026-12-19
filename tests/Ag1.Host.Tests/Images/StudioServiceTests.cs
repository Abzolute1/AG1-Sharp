using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Host.Images;
using Ag1.Host.Metering;
using Ag1.Testing.Manifest;
using Microsoft.Extensions.Time.Testing;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>In-memory responses, synthetic gradients and no provider credentials.</summary>
public sealed class StudioServiceTests : IDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-studio-");
    private readonly FakeTimeProvider _time = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static ImageRenderBody Local => new(ImageStudio.Local, "A small green leaf", 512, 512, Port: 7860);
    private static ImageRenderBody Paid => new(ImageStudio.OpenAi, "A blue flower", 1024, 1024, Model: "gpt-image-2", SendToOpenAi: true);

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public async Task A_masked_edit_preserves_the_original_pixels_outside_a_narrow_selection_even_if_the_provider_changes_everything()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 133, 79);
        var selection = new byte[133 * 79];
        selection.AsSpan(133 * 40, 39).Fill(255);
        selection[^1] = 255;
        var altered = new StudioPixels(512, 512, Enumerable.Repeat((byte)255, 512 * 512 * 4).ToArray());
        string reply = Convert.ToBase64String(await altered.EncodeAsync());
        var local = new Stub((_, _) => Reply(200, "{\"images\":[\"" + reply + "\"]}"));
        var remote = new Stub((_, _) => throw new InvalidOperationException("Unexpected remote request"));
        ImageCanvasBody canvas = await Service(local, remote).RenderAsync(Local with { Source = png, Mask = selection }, Ct);
        Assert.Equal(1, local.Count);
        Assert.Equal(0, remote.Count);
        Assert.Equal((133, 79), (canvas.Width, canvas.Height));
        Assert.Equal(133 * 79 * 4, canvas.Pixels.Length);
        StudioPixels before = await StudioPixels.SourceAsync(png);
        StudioPixels after = await StudioPixels.SourceAsync(canvas.Png.ToArray());
        for (int offset = 0; offset < selection.Length; offset++)
        {
            if (selection[offset] == 255)
            {
                before.Data.AsSpan(offset * 4, 4).Fill(255);
            }
        }

        Assert.Equal(before.Data, after.Data);
    }

    [Fact]
    public async Task A_generated_image_can_be_used_as_the_next_source_without_a_file_or_a_session()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 1024, 1024);
        string reply = "{\"data\":[{\"b64_json\":\"" + Convert.ToBase64String(png) + "\"}]}";
        var paths = new List<string>();
        var remote = new Stub((wire, _) =>
        {
            paths.Add(wire.Uri.AbsolutePath);
            return Reply(200, reply);
        });
        StudioService service = Service(null, remote);
        ImageCanvasBody first = await service.RenderAsync(Paid, Ct);
        ImageCanvasBody next = await service.RenderAsync(Paid with { Source = first.Png }, Ct);
        Assert.Equal(["/v1/images/generations", "/v1/images/edits"], paths);
        Assert.True(first.Pixels.Span.SequenceEqual(next.Pixels.Span));
        Assert.Equal((768, 768), (next.PreviewWidth, next.PreviewHeight));
        Assert.Equal((1024, 1024), (next.Width, next.Height));
    }

    [Fact]
    public async Task Opening_a_large_local_image_shows_the_actual_working_size_and_removes_trailing_private_bytes()
    {
        byte[] original = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 2048, 1024);
        byte[] extra = [.. original, .. "fake-location-private-metadata"u8];
        ImageCanvasBody preview = await StudioPixels.OpenAsync(new ImagePrepareBody(extra), Ct);
        Assert.Equal((1536, 768), (preview.Width, preview.Height));
        Assert.True(preview.Resized);
        Assert.Equal(-1, preview.Png.Span.IndexOf("fake-location-private-metadata"u8));
        ImageCanvasBody copy = IpcBody.Decode<ImageCanvasBody>(IpcBody.Encode(preview));
        Assert.True(preview.Png.Span.SequenceEqual(copy.Png.Span));
        Assert.True(preview.Pixels.Span.SequenceEqual(copy.Pixels.Span));
        await Assert.ThrowsAsync<Ag1Exception>(() => StudioPixels.OpenAsync(new ImagePrepareBody("not an image"u8.ToArray()), Ct));
    }

    [Fact]
    public async Task An_incomplete_photo_expires_and_cannot_be_mixed_with_a_second_import()
    {
        byte[] photo = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 48, 72);
        Array.Resize(ref photo, ImageStudio.MaxFileBytes + 1);
        photo[^1] = 99;
        int half = photo.Length / 2;
        var first = new ImagePrepareBody(photo.AsMemory(0, half)) { Transfer = 7 };
        var last = new ImagePrepareBody(photo.AsMemory(half)) { Transfer = 7 };
        using var upload = new ImageUpload(_time);
        Assert.Throws<Ag1Exception>(() => upload.Stage(first with { Transfer = null }));
        Assert.Throws<Ag1Exception>(() => upload.Stage(last));
        Assert.Throws<Ag1Exception>(() => upload.Stage(first with { File = new byte[ImageStudio.MaxPartBytes + 1] }));
        Assert.Throws<Ag1Exception>(() => upload.Complete(new ImagePrepareBody(photo)));
        upload.Stage(first);
        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.Throws<Ag1Exception>(() => upload.Complete(last));

        upload.Stage(first);
        upload.Stage(first with { Transfer = 8 });
        Assert.Throws<Ag1Exception>(() => upload.Complete(last));
        ImagePrepareBody assembled = upload.Complete(last with { Transfer = 8 });
        Assert.Null(assembled.Transfer);
        Assert.True(assembled.File.Span.SequenceEqual(photo));
        upload.Stage(first);
        Assert.Throws<Ag1Exception>(() => upload.Complete(last with { File = last.File[2..] }));
        Assert.Throws<Ag1Exception>(() => upload.Complete(last));
    }

    [Fact]
    public async Task An_unconfirmed_or_invalid_request_never_reaches_a_provider()
    {
        var fake = new Stub((_, _) => throw new InvalidOperationException());
        StudioService service = Service(fake, fake);
        byte[] source = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 2, 1);
        foreach (ImageRenderBody request in new[]
        {
            Paid with { SendToOpenAi = null }, Paid with { Mask = new byte[] { 255 } },
            Local with { Source = source, Mask = new byte[] { 0, 0 } },
            Local with { Source = source, Mask = new byte[] { 255, 1 } },
            Local with { Source = source, Mask = new byte[] { 255 } },
            Local with { Source = "bad data"u8.ToArray() },
        })
        {
            await Assert.ThrowsAsync<Ag1Exception>(() => service.RenderAsync(request, Ct));
        }

        _ = new UsageLimitStore(_folder).Set(null, 1_000_000_000_000);
        Ag1Exception limit = await Assert.ThrowsAsync<Ag1Exception>(() => service.RenderAsync(Paid, Ct));
        Assert.Equal(ErrorCodes.SpendLimitReached, limit.Code);
        Assert.Equal(0, fake.Count);
    }

    [Theory]
    [InlineData(302)]
    [InlineData(401)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(200)]
    public async Task Provider_replies_do_not_leak_secrets_trigger_downloads_or_retry(int status)
    {
        var remote = new Stub((_, _) => Reply(status, "{\"data\":[{\"url\":\"https://example.org/private-sample\"}]}"));
        Ag1Exception failure = await Assert.ThrowsAsync<Ag1Exception>(() => Service(null, remote).RenderAsync(Paid, Ct));
        Assert.DoesNotContain("private-sample", failure.Message, StringComparison.Ordinal);
        Assert.Equal(1, remote.Count);
    }

    [Fact]
    public async Task Cancelling_or_timing_out_releases_the_single_request_slot()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var local = new Stub(async (_, token) =>
        {
            entered.TrySetResult();
            await new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously).Task.WaitAsync(token);
            throw new InvalidOperationException();
        });
        StudioService service = Service(local);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task<ImageCanvasBody> pending = service.RenderAsync(Local, cancel.Token);
        await entered.Task.WaitAsync(Ct);
        Ag1Exception busy = await Assert.ThrowsAsync<Ag1Exception>(() => service.RenderAsync(Local, Ct));
        Assert.Equal(ErrorCodes.ProviderCapacity, busy.Code);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        Task<ImageCanvasBody> second = service.RenderAsync(Local, Ct);
        _time.Advance(StudioService.Deadline);
        Ag1Exception failed = await Assert.ThrowsAsync<Ag1Exception>(() => second);
        Assert.Equal(ErrorCodes.ProviderTimedOut, failed.Code);
        Assert.Equal(2, local.Count);
    }

    [Fact]
    public async Task A_reference_capable_model_receives_the_photo_as_an_edit_with_no_mask_or_credentials()
    {
        byte[] jpeg = await ImageSamples.EncodeAsync(BitmapEncoder.JpegEncoderId, 384, 512);
        byte[] output = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        var local = new Stub((wire, _) =>
        {
            Assert.Empty(wire.SecretHeaders);
            Assert.True(wire.Scope.Local);
            Assert.Equal("127.0.0.1", wire.Uri.Host);
            if (wire.Method is "GET")
            {
                Assert.Equal("/sdcpp/v1/capabilities", wire.Uri.AbsolutePath);
                Assert.Null(wire.Body);
                return Reply(200, """{"features_by_mode":{"img_gen":{"ref_images":true}}}""");
            }

            Assert.Equal("POST", wire.Method);
            Assert.Equal("/v1/images/edits", wire.Uri.AbsolutePath);
            string sent = Encoding.UTF8.GetString(wire.Body!.Value.Span);
            Assert.Contains("name=\"image[]\"; filename=\"canvas.png\"", sent, StringComparison.Ordinal);
            Assert.Contains("Make me have a flanell outfit, preserve my face and all other features", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("name=\"model\"", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("name=\"mask\"", sent, StringComparison.Ordinal);
            Assert.DoesNotContain("init_images", sent, StringComparison.Ordinal);
            Assert.Contains("all other features\n\nChange only what was requested.", sent, StringComparison.Ordinal);
            return Reply(200, "{\"data\":[{\"b64_json\":\"" + Convert.ToBase64String(output) + "\"}]}");
        });
        var request = Local with { Source = jpeg, Prompt = "Make me have a flanell outfit, preserve my face and all other features" };
        ImageCanvasBody result = await Service(local).RenderAsync(request, Ct);
        Assert.Equal((384, 512), (result.Width, result.Height));
        Assert.Equal(2, local.Count);
    }

    [Fact]
    public void The_reference_reminder_never_truncates_or_repeats_the_user_message()
    {
        const string request = "No, make their arm robotic";
        string scoped = LocalImageFeatures.EditPrompt(request);
        Assert.StartsWith(request + "\n\nChange only what was requested.", scoped, StringComparison.Ordinal);
        Assert.Equal(scoped, LocalImageFeatures.EditPrompt(scoped));
        string full = new('x', ImageStudio.MaxPrompt);
        Assert.Equal(full, LocalImageFeatures.EditPrompt(full));
    }

    [Fact]
    public async Task A_failed_reference_request_never_replays_the_photo_through_another_route()
    {
        byte[] photo = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 84, 76);
        var local = new Stub((wire, _) => wire.Method is "GET"
            ? Reply(200, """{"features_by_mode":{"img_gen":{"ref_images":true}}}""")
            : Reply(404, "not here"));
        var result = await Assert.ThrowsAsync<Ag1Exception>(() => Service(local).RenderAsync(Local with { Source = photo }, Ct));
        Assert.Equal(ErrorCodes.ProviderRejected, result.Code);
        Assert.Equal(2, local.Count);
    }

    [Theory]
    [InlineData("<html>webui</html>")]
    [InlineData("""{"ref_images":true}""")]
    [InlineData("""{"features_by_mode":{"vid_gen":{"ref_images":true}}}""")]
    [InlineData("""{"features_by_mode":{"img_gen":{"ref_images":false}}}""")]
    [InlineData("""{"features_by_mode":{"img_gen":{"ref_images":"true"}}}""")]
    public void Unsupported_or_unrelated_capabilities_do_not_switch_the_edit_protocol(string reply)
    {
        Assert.False(LocalImageFeatures.HasReferences(Encoding.UTF8.GetBytes(reply)));
    }

    [Fact]
    public async Task A_model_description_cannot_override_local_server_options()
    {
        var local = new Stub((_, _) => throw new InvalidOperationException());
        var result = await Assert.ThrowsAsync<Ag1Exception>(() => Service(local).RenderAsync(Local with { Prompt = "A bird <sd_cpp_extra_args>{}</sd_cpp_extra_args>" }, Ct));
        Assert.Equal(ErrorCodes.ProviderProfileInvalid, result.Code);
        Assert.Equal(0, local.Count);
    }

    private StudioService Service(Stub? local, Stub? remote = null) =>
        new(remote ?? new Stub((_, _) => throw new InvalidOperationException()), origin =>
        {
            Assert.Equal("http://127.0.0.1:7860", origin);
            return Assert.IsType<Stub>(local);
        }, new UsageLimitStore(_folder), _time);

    private static Task<EgressResponse> Reply(int status, string text) =>
        Task.FromResult(new EgressResponse(status, [], new MemoryStream(Encoding.UTF8.GetBytes(text)), new MemoryStream()));

    private sealed class Stub(Func<EgressRequest, CancellationToken, Task<EgressResponse>> respond) : IEgressClient
    {
        public int Count { get; private set; }

        public Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
        {
            Count++;
            return respond(request, cancellationToken);
        }
    }
}
