using System.Globalization;
using Ag1.Desktop.UiTests.Support;
using Ag1.Domain.Providers;
using Ag1.Host;
using Ag1.Host.Egress;
using Ag1.Host.Images;
using Ag1.Testing.Providers;

namespace Ag1.Desktop.UiTests.Conversation;

/// <summary>A visible owner connection, a real Host and a synthetic local WebUI reply.</summary>
[Collection(SerialTiming.Name)]
public sealed class ImageOwnerUiTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_real_chat_can_generate_edit_and_step_back_without_sending_a_chat_message()
    {
        await using var server = new FixtureServer();
        byte[] sample = await ImageCodec.EncodeAsync(Enumerable.Repeat((byte)255, 512 * 512 * 4).ToArray(), 512, 512, "image/png");
        string answer = "{\"images\":[\"" + Convert.ToBase64String(sample) + "\"]}";
        server.Respond(call => call.Target.StartsWith("/sdapi/v1/", StringComparison.Ordinal)
            ? FixtureAnswer.Text(200, answer) : FixtureAnswer.Text(404, "no model"));
        ProviderProfile local = ProviderProfile.LocalDefault with { BaseUrl = new Uri(server.Origin) };
        await using DesktopHost host = await DesktopHost.StartAsync(new ProviderComposition(local, new SystemResolver(), new ProviderConnector(), new EmptyVault(), [server.Origin]), Ct);
        string session = await host.CreateSessionAsync(transcript: null);
        // The production verifier rightly rejects hidden windows for owner-only operations.
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: false, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        (await app.ElementAsync("composer.images", Ct)).Invoke();
        (await app.ElementAsync("image.options", Ct)).Invoke();
        (await app.ElementAsync("image.port", Ct)).SetValue(server.Port.ToString(CultureInfo.InvariantCulture));
        (await app.ElementAsync("image.options", Ct)).Invoke();
        (await app.ElementAsync("composer.input", Ct)).SetValue("Draw a red triangle");
        (await ImageEditorUiTests.ButtonAsync(app, "Generate image", enabled: true)).Invoke();
        await app.ElementAsync("image.expand", Ct);
        await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId.EndsWith(".image1.picture", StringComparison.Ordinal)), "the generated image in the transcript", Ct);
        Assert.Equal(string.Empty, (await app.ElementAsync("composer.input", Ct)).ValueText);
        Assert.Null(Element.Find(app.Uia, app.Window, "image.prompt"));
        (await app.ElementAsync("composer.input", Ct)).SetValue("Add a circle");
        (await ImageEditorUiTests.ButtonAsync(app, "Edit whole image", enabled: true)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static e => string.Equals(e.Name, "2 / 2", StringComparison.Ordinal)), "second image", Ct);
        (await app.ElementAsync("image.previous", Ct)).Invoke();
        await app.UntilAsync(static visible => visible.Any(static e => string.Equals(e.Name, "1 / 2", StringComparison.Ordinal)), "previous image", Ct);
        Assert.True((await app.ElementAsync("image.next", Ct)).Enabled);
        Assert.True((await app.ElementAsync("image.attach", Ct)).Enabled);
        (await app.ElementAsync("image.close", Ct)).Invoke();
        await app.ElementAsync("composer.send", Ct);
        Assert.Null(Element.Find(app.Uia, app.Window, "image.tools"));
        const string Edit = ".image1.edit";
        IReadOnlyList<Element> results = await app.UntilAsync(static shown => shown.Any(static e => e.AutomationId.EndsWith(Edit, StringComparison.Ordinal) && e.Enabled), "inline edit action", Ct);
        Assert.Contains(results, static e => e.AutomationId.EndsWith(".image1.save", StringComparison.Ordinal) && e.Enabled);
        results.First(static e => e.AutomationId.EndsWith(Edit, StringComparison.Ordinal)).Invoke();
        await app.ElementAsync("image.expand", Ct);
        Assert.Equal(string.Empty, (await app.ElementAsync("composer.input", Ct)).ValueText);
        Assert.Null(Element.Find(app.Uia, app.Window, "image.consent"));
        Assert.Equal(["/sdapi/v1/txt2img", "/sdapi/v1/img2img"], server.Requests.Where(static r => string.Equals(r.Method, "POST", StringComparison.Ordinal)).Select(static r => r.Target), StringComparer.Ordinal);
    }
}
