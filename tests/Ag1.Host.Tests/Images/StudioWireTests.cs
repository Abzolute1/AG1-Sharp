using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Host.Images;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>Exercise both image protocols with synthetic files. No image API or credential is needed.</summary>
public sealed class StudioWireTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Generating_uses_only_the_selected_service_and_key()
    {
        const string prompt = "A misty hillside, twilight. 雪";
        var request = new ImageRenderBody(ImageStudio.OpenAi, prompt, 1536, 1024, Model: "gpt-image-2", SendToOpenAi: true);
        EgressRequest remote = StudioWire.Build(request, null);
        Assert.Equal("POST", remote.Method);
        Assert.Equal("https://api.openai.com/v1/images/generations", remote.Uri.AbsoluteUri);
        Assert.False(remote.Scope.SelfHosted);
        Assert.Equal("https://api.openai.com", Assert.Single(remote.Scope.Origins));
        Assert.Equal(new SecretHeader("Authorization", "openai", "Bearer "), Assert.Single(remote.SecretHeaders));
        using JsonDocument body = JsonDocument.Parse(remote.Body!.Value);
        Assert.Equal(prompt, body.RootElement.GetProperty("prompt").GetString());
        Assert.Equal("1536x1024", body.RootElement.GetProperty("size").GetString());
        Assert.Equal("png", body.RootElement.GetProperty("output_format").GetString());
        Assert.Equal(1, body.RootElement.GetProperty("n").GetInt32());

        EgressRequest local = StudioWire.Build(new ImageRenderBody(ImageStudio.Local, prompt, 512, 768, Port: 7860), null);
        Assert.Equal("http://127.0.0.1:7860/sdapi/v1/txt2img", local.Uri.AbsoluteUri);
        Assert.True(local.Scope.Local);
        Assert.Empty(local.SecretHeaders);
        Assert.DoesNotContain(local.Headers, pair => pair.Key is "Authorization");
        using JsonDocument payload = JsonDocument.Parse(local.Body!.Value);
        Assert.False(payload.RootElement.GetProperty("save_images").GetBoolean());
        Assert.False(payload.RootElement.TryGetProperty("init_images", out _));
        Assert.Equal(768, payload.RootElement.GetProperty("height").GetInt32());
    }

    [Fact]
    public async Task A_local_mask_is_white_where_an_OpenAI_mask_is_transparent_and_both_have_the_input_size()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 64, 64);
        var mask = new byte[64 * 64];
        mask[0] = byte.MaxValue;
        var local = new ImageRenderBody(ImageStudio.Local, "Change this corner", 512, 512, Port: 7860, Source: png, Mask: mask);
        StudioEdit? first = await StudioEdit.PrepareAsync(local, Ct);
        Assert.NotNull(first);
        StudioPixels white = await StudioPixels.SourceAsync(first.Mask!);
        Assert.Equal((512, 512), (white.Width, white.Height));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, white.Data[..4]);
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, white.Data[^4..]);
        EgressRequest edit = StudioWire.Build(local, first);
        Assert.Equal("/sdapi/v1/img2img", edit.Uri.AbsolutePath);
        using JsonDocument body = JsonDocument.Parse(edit.Body!.Value);
        Assert.Equal(first.Mask, body.RootElement.GetProperty("mask").GetBytesFromBase64());
        Assert.Equal(first.Input, body.RootElement.GetProperty("init_images")[0].GetBytesFromBase64());
        Assert.False(body.RootElement.GetProperty("include_init_images").GetBoolean());

        var cloud = new ImageRenderBody(ImageStudio.OpenAi, "Éditer le coin", 1024, 1024, Model: "gpt-image-2", SendToOpenAi: true, Source: png, Mask: mask);
        StudioEdit? second = await StudioEdit.PrepareAsync(cloud, Ct);
        Assert.NotNull(second);
        StudioPixels alpha = await StudioPixels.SourceAsync(second.Mask!);
        Assert.Equal((1024, 1024), (alpha.Width, alpha.Height));
        Assert.Equal(0, alpha.Data[3]);
        Assert.Equal(255, alpha.Data[^1]);
        EgressRequest upload = StudioWire.Build(cloud, second);
        Assert.Equal("/v1/images/edits", upload.Uri.AbsolutePath);
        string type = Assert.Single(upload.Headers, pair => pair.Key is "Content-Type").Value;
        Assert.StartsWith("multipart/form-data; boundary=", type, StringComparison.Ordinal);
        string sent = Encoding.UTF8.GetString(upload.Body!.Value.Span);
        Assert.Contains("name=\"mask\"; filename=\"selection.png\"", sent, StringComparison.Ordinal);
        Assert.Contains("name=\"image[]\"; filename=\"canvas.png\"", sent, StringComparison.Ordinal);
        Assert.Contains("Éditer le coin", sent, StringComparison.Ordinal);
        Assert.EndsWith("--" + type.Split('=')[1] + "--\r\n", sent, StringComparison.Ordinal);
        Assert.True(upload.Body.Value.Span.IndexOf(second.Mask.AsSpan()) >= 0);
        Assert.True(upload.Body.Value.Span.IndexOf(second.Input.AsSpan()) >= 0);
    }

    [Fact]
    public void An_unavailable_managed_engine_cannot_send_a_photo_to_any_server()
    {
        var unavailable = new ImageRenderBody(ImageStudio.Local, "Change the sleeve", 512, 512, Port: 0, Source: new byte[] { 1, 2, 3 });
        var fault = Assert.Throws<Ag1Exception>(() => StudioWire.Origin(unavailable));
        Assert.Contains("Local models", fault.Message, StringComparison.Ordinal);
        Assert.Contains("Nothing was sent", fault.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Invalid_models_unconfirmed_uploads_and_crossed_settings_are_refused()
    {
        var paid = new ImageRenderBody(ImageStudio.OpenAi, "Test", 1024, 1024, Model: "gpt-image-2", SendToOpenAi: true);
        var local = new ImageRenderBody(ImageStudio.Local, "Test", 512, 512, Port: 7860);
        foreach (ImageRenderBody wrong in new[]
        {
            paid with { SendToOpenAi = false }, paid with { SendToOpenAi = null }, paid with { Model = null },
            paid with { Model = "https://example.org/key" }, paid with { Model = "x\r\nHeader" },
            paid with { Port = 7860 }, paid with { Width = int.MaxValue }, paid with { Prompt = "\t" },
            local with { Model = paid.Model }, local with { Port = 80 }, local with { Port = 65536 },
            local with { SendToOpenAi = true }, local with { Width = -1 }, local with { Service = "other" },
            local with { Prompt = new string('a', 4001) }, local with { Prompt = "x\0y" },
        })
        {
            Assert.Throws<Ag1Exception>(() => StudioWire.Origin(wrong));
        }
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("{\"images\":[\"https://example.org/file\"]}", true)]
    [InlineData("{\"data\":[{\"url\":\"https://example.org/file\"}]}", false)]
    [InlineData("{\"images\":[\"aA==\",\"aA==\"]}", true)]
    [InlineData("{\"images\":[],\"images\":[\"aA==\"]}", true)]
    [InlineData("{\"images\":[\"data:text/html;base64,Zm9v\"]}", true)]
    [InlineData("{\"data\":[{\"b64_json\":7}]}", false)]
    [InlineData("{bad", false)]
    public void Only_one_inline_picture_is_accepted(string value, bool local)
    {
        Ag1Exception error = Assert.Throws<Ag1Exception>(() => StudioWire.Read(Encoding.UTF8.GetBytes(value), local));
        Assert.Equal(ErrorCodes.ProviderResponseMalformed, error.Code);
        Assert.DoesNotContain("example.org", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_webui_data_prefix_is_also_accepted()
    {
        Assert.Equal("foo"u8.ToArray(), StudioWire.Read("{\"images\":[\"data:image/png;base64,Zm9v\"]}"u8.ToArray(), true));
    }
}
