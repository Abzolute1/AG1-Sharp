using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Ids;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>
/// A real Host, owner desktop and WebView2 picture round trip when the unseen window inherits Windows' hidden startup state.
/// This is the exact native path the supervised dev runner uses: no browser process, CDP client or screen capture is substituted.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class PreviewPictureUiTests
{
    private const string Page = "<!doctype html><html><body style=\"margin:0;background:#123456;color:#fff;font:48px sans-serif\"><h1>CAPTURE READY</h1></body></html>";
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_hidden_unseen_native_window_returns_a_picture_through_the_host()
    {
        await PictureAsync(startHidden: true, warmSurface: false, selectSession: false);
    }

    [Fact]
    public async Task An_unseen_native_window_started_normally_returns_a_picture_through_the_host()
    {
        await PictureAsync(startHidden: false, warmSurface: false, selectSession: false);
    }

    [Fact]
    public async Task A_hidden_unseen_native_window_with_a_selected_session_returns_a_picture_through_the_host()
    {
        await PictureAsync(startHidden: true, warmSurface: true, selectSession: true);
    }

    [Fact]
    public async Task A_hidden_unseen_native_window_with_a_warm_surface_returns_a_picture_without_selecting_the_model_session()
    {
        await PictureAsync(startHidden: true, warmSurface: true, selectSession: false);
    }

    private static async Task PictureAsync(bool startHidden, bool warmSurface, bool selectSession)
    {
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        if (warmSurface)
        {
            await host.PromptAsync(await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say("Done."))), "Warm the native conversation surface.");
            BoardApp.Window(host.Options.DataDirectory, 1600, 1000);
        }

        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        environment["AG1S_DEV_HEADLESS_OWNER"] = "1";
        if (startHidden)
        {
            environment["AG1S_DESKTOP_TEST_START_HIDDEN"] = "1";
        }
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: true, environment, Ct);
        await host.PreviewAttached.WaitAsync(TimeSpan.FromSeconds(60), Ct);

        string session = await host.CreateSessionAsync(Transcript());
        await File.WriteAllTextAsync(Path.Combine(host.WorkspaceOf(session), "index.html"), Page, Ct);
        if (selectSession)
        {
            (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        }

        await host.PromptAsync(session, "Take the supplied page picture.");

        TestClient owner = await host.OwnerClientAsync();
        CallResultBody result = await owner.CallAsync<CallResultReadBody, CallResultBody>(UiMethods.ConversationResult, new CallResultReadBody(SessionId.Parse(session), "picture"));
        Assert.True(result.IsError != true && result.Text.Length > 0, result.Detail);
        using JsonDocument data = JsonDocument.Parse(result.Text);
        Assert.Contains("A picture of index.html", data.RootElement.GetProperty("text").GetString(), StringComparison.Ordinal);
        string hex = data.RootElement.GetProperty("picture").GetProperty("sha256").GetString()!.Split(':')[^1];
        string stored = Assert.Single(Directory.EnumerateFiles(host.Options.DataDirectory, hex[2..], SearchOption.AllDirectories));
        byte[] picture = await File.ReadAllBytesAsync(stored, Ct);
        Assert.True(picture.AsSpan().StartsWith(PngSignature), "The native preview did not store a PNG.");
    }

    private static string Transcript() => DesktopHost.Script(
        Call("open", "preview", "{\"action\":\"open\",\"target\":\"index.html\"}"),
        Call("picture", "preview", "{\"action\":\"picture\"}"),
        ModelScript.Say("The native page picture arrived."),
        ModelScript.Say("Done."));

    private static IReadOnlyList<Contracts.Model.ModelEvent> Call(string id, string tool, string arguments) => ModelScript.Call((id, tool, arguments));
}
