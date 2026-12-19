using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Tests.Egress.Support;
using Ag1.Host.Tests.Providers.Support;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Providers;
using Ag1.Testing.Secrets;
using Windows.Graphics.Imaging;

namespace Ag1.Host.Tests.Images;

/// <summary>The shipped router and egress path over a real pipe. Only synthetic pixels and loopback servers.</summary>
public sealed class StudioPipeTests : IAsyncDisposable
{
    private readonly FixtureServer _server = new();

    public ValueTask DisposeAsync() => _server.DisposeAsync();

    [Fact]
    public async Task Only_the_owner_can_open_or_render_an_image_and_opening_works_offline()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 65, 48);
        var file = new ImagePrepareBody(png);
        var request = new ImageRenderBody(ImageStudio.Local, "Make the sky blue", 512, 512, Port: _server.Port);
        await using HostBench bench = await HostBench.StartAsync();
        TestClient owner = await bench.ConnectAsync();
        await using TestClient script = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);
        ImageCanvasBody preview = await owner.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, file);
        Assert.Equal((65, 48), (preview.Width, preview.Height));
        HostCallException decode = await Assert.ThrowsAsync<HostCallException>(() =>
            script.CallAsync<ImagePrepareBody, ImageCanvasBody>(ImageMethods.Prepare, file));
        HostCallException render = await Assert.ThrowsAsync<HostCallException>(() => SendAsync(script, request));
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, decode.Code);
        Assert.Equal(ErrorCodes.RoleNotPermitted.Value, render.Code);
        HostCallException blocked = await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
        Assert.Equal(ErrorCodes.OfflineViolation.Value, blocked.Code);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_local_generation_and_edit_use_only_the_selected_loopback_server_and_no_key()
    {
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 512, 512);
        _server.Respond(_ => FixtureAnswer.Text(200, "{\"images\":[\"" + Convert.ToBase64String(png) + "\"]}"));
        var vault = new InMemoryVault(Redactor.Shared);
        var resolver = new ScriptedResolver();
        var providers = new ProviderComposition(ProviderProfile.LocalDefault, resolver, new ProviderConnector(), vault, [_server.Origin]);
        await using HostBench bench = await HostBench.StartAsync(providers: providers);
        TestClient owner = await bench.ConnectAsync();
        var request = new ImageRenderBody(ImageStudio.Local, "A turquoise lake", 512, 512, Port: _server.Port);

        ImageCanvasBody first = await SendAsync(owner, request);
        ImageCanvasBody next = await SendAsync(owner, request with { Source = first.Png, Prompt = "Add a canoe" });

        Assert.Equal((512, 512), (next.Width, next.Height));
        Assert.Equal(["/sdapi/v1/txt2img", "/sdapi/v1/img2img"], _server.Requests.Select(static call => call.Target), StringComparer.Ordinal);
        Assert.All(_server.Requests, static call =>
        {
            Assert.Equal("POST", call.Method);
            Assert.Null(call.Header("Authorization"));
        });
        Assert.Empty(resolver.Asked);
        Assert.Equal(0, vault.Asked);
    }

    [Fact]
    public async Task Cloud_edits_require_fresh_consent_and_the_host_injects_only_the_OpenAI_key()
    {
        const string sample = "image-test-value-1f34f069";
        byte[] png = await ImageSamples.EncodeAsync(BitmapEncoder.PngEncoderId, 1024, 1024);
        _server.Respond(_ => FixtureAnswer.Text(200, "{\"data\":[{\"b64_json\":\"" + Convert.ToBase64String(png) + "\"}]}"));
        var vault = new InMemoryVault(Redactor.Shared);
        vault.Set("openai", sample);
        var resolver = new ScriptedResolver().Answer("api.openai.com", "93.184.215.14");
        var providers = new ProviderComposition(ProviderProfile.LocalDefault, resolver, new FixtureConnector(_server), vault, []);
        await using HostBench bench = await HostBench.StartAsync(offline: false, providers: providers);
        TestClient owner = await bench.ConnectAsync();
        var request = new ImageRenderBody(ImageStudio.OpenAi, "Add a scarf", 1024, 1024, Model: "gpt-image-2", Source: png);

        await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
        Assert.Empty(resolver.Asked);
        Assert.Equal(0, vault.Asked);
        ImageCanvasBody image = await SendAsync(owner, request with { SendToOpenAi = true });
        await Assert.ThrowsAsync<HostCallException>(() => SendAsync(owner, request));
        Assert.Equal((1024, 1024), (image.Width, image.Height));
        FixtureRequest call = Assert.Single(_server.Requests);
        Assert.Equal("/v1/images/edits", call.Target);
        Assert.Equal("Bearer " + sample, call.Header("Authorization"));
        Assert.DoesNotContain(sample, Encoding.UTF8.GetString(call.Body.Span), StringComparison.Ordinal);
        Assert.Equal(1, vault.Asked);
    }

    private static Task<ImageCanvasBody> SendAsync(TestClient owner, ImageRenderBody request) =>
        owner.CallAsync<ImageRenderBody, ImageCanvasBody>(ImageMethods.Render, request);
}
