using System.Diagnostics;
using System.Globalization;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// Pictures of Models → Local models' "Model server" group for the owner's review (2026-12-13): the switch "Keep the model server running
/// when AG1 closes" off and on with no server of AG1's, and on with a kept server running (a stand-in, written down as an earlier run of
/// AG1 leaves it, so the app takes it back as it starts and offers "Stop the server"); dark and light, 100% and 150%. On the way it checks
/// what a picture cannot: the switch's state, its line, the state words and the stop action by automation id. The stand-in is a Windows
/// PowerShell that waits on its input, started here and ended here by id. Written to the folder <c>AG1_KEEP_SERVER_OUT</c> names, and
/// skipped without it.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class KeepServerScreenshotTests
{
    private const string OutVariable = "AG1_KEEP_SERVER_OUT";

    /// <summary>The switch off; on; on with a kept server running.</summary>
    private const string Off = "off", On = "on", Kept = "kept";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, int, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, int, string>();
            foreach (string state in new[] { Off, On, Kept })
            {
                foreach (string theme in new[] { nameof(ThemeChoice.Graphite), nameof(ThemeChoice.Light) })
                {
                    cases.Add(theme, 100, state);
                    cases.Add(theme, 150, state);
                }
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_model_server_group_drawn_for_the_owners_review(string theme, int scale, string state)
    {
        string? output = Environment.GetEnvironmentVariable(OutVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(output), $"Set {OutVariable} to the folder the pictures go to.");
        string tone = string.Equals(theme, nameof(ThemeChoice.Light), StringComparison.Ordinal) ? "light" : "dark";
        bool keep = !string.Equals(state, Off, StringComparison.Ordinal);
        await using DesktopHost host = await OwnerApp.HostAsync(Ct);
        string desktop = Path.Combine(host.Options.DataDirectory, "desktop");
        Directory.CreateDirectory(desktop);
        await File.WriteAllTextAsync(DisplayPreferences.FileIn(host.Options.DataDirectory), $"window=20,20,1800,1125,False\ntheme={theme}\nui.scale={scale}\nlocalserver.keep={keep}\n", Ct);
        using Process? server = string.Equals(state, Kept, StringComparison.Ordinal) ? await KeptAsync(desktop) : null;
        try
        {
            await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: true, new Dictionary<string, string>(StringComparer.Ordinal) { ["AG1S_DESKTOP_SAMPLES"] = "1" }, Ct);
            // At 150% a compact display folds the sidebar. Exercise the toggle before
            // capturing the model-server controls at their specified review size.
            if (scale == 150)
            {
                PolishCapture.Resize(app, ("compact", 960, 768));
                Element toggle = await app.ElementAsync("shell.toggle-sidebar", Ct);
                await app.UntilAsync(static shown => shown.All(static element => element.AutomationId is not "sidebar.settings"), "the compact sidebar to fold", Ct);
                toggle.Invoke();
            }

            (await app.ElementAsync("sidebar.settings", Ct)).Invoke();
            PolishCapture.Resize(app, ("server", 1800, 1125));
            (await app.ElementAsync("settings.models", Ct)).Invoke();
            (await app.ElementAsync("settings.topic.local", Ct)).Invoke();
            await app.ElementAsync("localmodels.model.qwen36-35b", Ct);
            await SettingsScroll.RevealAsync(app, "localmodels.server.state", Ct, whole: true);

            Assert.Equal("Keep the model server running when AG1 closes", (await app.ElementAsync("localmodels.server.keep", Ct)).Name);
            string line = (await app.ElementAsync("localmodels.server.keep.line", Ct)).Name;
            Assert.StartsWith(keep ? "The server keeps running after you close AG1" : "The server AG1 started stops when you close AG1", line, StringComparison.Ordinal);
            string words = (await app.ElementAsync("localmodels.server.state", Ct)).Name;
            Assert.Equal(server is null ? "No server AG1 started is running." : "A server AG1 started is running.", words);
            Assert.Equal(server is not null, Element.Find(app.Uia, app.Window, "localmodels.server.stop") is not null);

            WindowCapture capture = WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400));
            Directory.CreateDirectory(output!);
            capture.Save(Path.Combine(output!, $"keep-server-{state}-{tone}-{scale}.png"));
            Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
        }
        finally
        {
            if (server is { HasExited: false })
            {
                server.Kill();
            }
        }
    }

    /// <summary>A stand-in server that waits on its input, written down in <paramref name="desktop"/> as a kept server of an earlier run.</summary>
    private static async Task<Process> KeptAsync(string desktop)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), "-NoProfile -NonInteractive -Command \"[Console]::WriteLine('ready'); [Console]::In.ReadLine()\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
        };
        Process server = Process.Start(start) ?? throw new InvalidOperationException("The stand-in server did not start.");
        try
        {
            // Wait for the stand-in's own ready signal. Process.Start can precede MainModule on ARM.
            string? state = await server.StandardOutput.ReadLineAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(20), Ct);
            Assert.Equal("ready", state);
            string record = string.Create(CultureInfo.InvariantCulture, $"{server.Id}\t{server.StartTime.ToFileTimeUtc()}\t{start.FileName}\n");
            await File.WriteAllTextAsync(Path.Combine(desktop, "local-server.owned"), record, Ct);
            return server;
        }
        catch
        {
            server.StandardInput.Close();
            server.Dispose();
            throw;
        }
    }
}
