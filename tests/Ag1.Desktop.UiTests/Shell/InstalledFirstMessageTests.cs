using System.Diagnostics;
using System.Text;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Providers;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Shell;

/// <summary>Only in the isolated validation checkout, under a new, disposable standard Windows profile.</summary>
[Collection(SerialTiming.Name)]
public sealed class InstalledFirstMessageTests
{
    private const string Question = "Say hello from the local test server.";
    private const string Answer = "Hello from the blue valley.";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Open_installer_then_pick_a_local_model_send_and_read_the_first_answer()
    {
        string account = Environment.UserName;
        Assert.Matches("^ag1ci[0-9a-f]{10}$", account);
        Assert.Equal(account, Environment.GetEnvironmentVariable("AG1S_DISPOSABLE_TEST_ACCOUNT"), StringComparer.Ordinal);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string install = Path.Combine(local, "Programs", "AG1Sharp");
        Assert.False(Directory.Exists(install));
        Assert.False(Directory.Exists(Path.Combine(local, "AG1Sharp")));
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\", local, StringComparison.OrdinalIgnoreCase);
        string file = Path.Combine(RepositoryPaths.Root, "artifacts", "candidate", "AG1Sharp-Setup.exe");
        string? version = FileVersionInfo.GetVersionInfo(file).ProductVersion;
        Assert.StartsWith("0.1.1+", version, StringComparison.Ordinal);
        await using var fixture = new FixtureServer(8080);
        string stream = (await File.ReadAllTextAsync(Path.Combine(RepositoryPaths.Root, "fixtures", "providers", "openai", "text-simple.sse"), Ct))
            .Replace("qwen3.6-35b-a3b", "valley-test-7b", StringComparison.Ordinal)
            .Replace("Hello.", Answer, StringComparison.Ordinal);
        fixture.Respond(request => request.Target switch
        {
            "/v1/models" => FixtureAnswer.Text(200, """{"object":"list","data":[{"id":"valley-test-7b","object":"model","owned_by":"fixture"}]}"""),
            "/props" => FixtureAnswer.Text(200, """{"default_generation_settings":{"n_ctx":32768},"model_path":"valley-test-7b.gguf"}"""),
            "/health" => FixtureAnswer.Text(200, """{"status":"ok"}"""),
            "/v1/chat/completions" when Encoding.UTF8.GetString(request.Body.Span).Contains(Question, StringComparison.Ordinal)
                => FixtureAnswer.EventStream(stream),
            _ => FixtureAnswer.Text(404, "{}"),
        });

        using var uia = new Uia();
        var start = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(file)! };
        foreach (string name in start.Environment.Keys.Where(static key => key.StartsWith("AG1", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            start.Environment.Remove(name);
        }

        using Process wrapper = Process.Start(start)!;
        IUIAutomationElement setup = await WindowAsync(uia, "ag1s-setup");
        uia.Watch(setup);
        (await ReadyAsync(uia, setup, "setup.primary", "Install")).Invoke();
        (await ReadyAsync(uia, setup, "setup.primary", "Open AG1")).Invoke();
        IUIAutomationElement app = await WindowAsync(uia, "ag1s-desktop");
        uia.Watch(app);
        Assert.Equal(version, FileVersionInfo.GetVersionInfo(Path.Combine(install, "ag1s-desktop.exe")).ProductVersion);
        Assert.Equal(version, FileVersionInfo.GetVersionInfo(Path.Combine(install, "ag1s-host.exe")).ProductVersion);
        await ReadyAsync(uia, app, "start.box");
        (await ReadyAsync(uia, app, "start.model")).Invoke();
        (await ReadyAsync(uia, app, "composer.model.local")).Invoke();
        await uia.UntilAsync(() => Element.Find(uia, app, "composer.model.local") is null ? app : null, TimeSpan.FromSeconds(30), "the picker to close", Ct);
        (await ReadyAsync(uia, app, "start.box")).SetValue(Question);
        (await ReadyAsync(uia, app, "start.send")).Invoke();
        await ReadyAsync(uia, app, "composer.input");
        await uia.UntilAsync(() => Element.Visible(uia, app).FirstOrDefault(static row => row.Name.Contains(Answer, StringComparison.Ordinal)),
            TimeSpan.FromSeconds(60), "the local model response to appear in chat", Ct);
        Assert.Contains(fixture.Requests, static request => string.Equals(request.Target, "/v1/models", StringComparison.Ordinal));
        Assert.Contains(fixture.Requests, static request => string.Equals(request.Target, "/v1/chat/completions", StringComparison.Ordinal)
            && Encoding.UTF8.GetString(request.Body.Span).Contains(Question, StringComparison.Ordinal));
        Assert.Contains(Element.Visible(uia, app), static row => string.Equals(row.Name, Question, StringComparison.Ordinal)
            && row.AutomationId.StartsWith("conversation.prompt.trn_", StringComparison.Ordinal));
        Assert.Equal(string.Empty, (await ReadyAsync(uia, app, "composer.input")).ValueText);
        await wrapper.WaitForExitAsync(Ct);
        Assert.Equal(0, wrapper.ExitCode);
    }

    private static Task<Element> ReadyAsync(Uia uia, IUIAutomationElement root, string id, string? caption = null) =>
        uia.UntilAsync(() => Element.Find(uia, root, id) is { Enabled: true } button
            && (caption is null || string.Equals(button.Name, caption, StringComparison.Ordinal)) ? button : null,
            TimeSpan.FromSeconds(90), id + " " + caption, Ct);

    private static Task<IUIAutomationElement> WindowAsync(Uia uia, string image) =>
        uia.UntilAsync(() =>
        {
            foreach (Process process in Process.GetProcessesByName(image))
            {
                using (process)
                {
                    if (uia.Root.FindFirst(TreeScope.TreeScope_Children, uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_ProcessIdPropertyId, process.Id)) is { } window)
                    {
                        return window;
                    }
                }
            }

            return null;
        }, TimeSpan.FromSeconds(90), image, Ct);
}
