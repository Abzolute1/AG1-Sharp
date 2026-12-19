using Ag1.Desktop.UiTests.Support;

namespace Ag1.Desktop.UiTests.Preview;

/// <summary>The owner's app, unseen, with the debug build's board probe on (<see cref="BoardHand"/>), as <see cref="OwnerApp"/> starts it.</summary>
internal static class BoardApp
{
    /// <summary>The window's size for the next start, with the session's details closed so that the pane has the room beside the conversation.</summary>
    public static void Window(string dataDirectory, int width, int height)
    {
        string file = Ag1.Desktop.Presentation.Design.DisplayPreferences.FileIn(dataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"window=20,20,{width},{height},False\npanel.open=False\n"));
    }

    /// <summary>The app, unseen, connected to <paramref name="host"/> as the owner, its board probe on.</summary>
    public static async Task<DesktopApp> LaunchAsync(DesktopHost host, CancellationToken cancellationToken, Action<DesktopApp>? arrange = null)
    {
        var probe = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [BoardHand.Variable] = "1",
            ["AG1S_DESKTOP_TEST_START_HIDDEN"] = "1",
        };
        DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, unseen: true, probe, cancellationToken);
        try
        {
            arrange?.Invoke(app);
            await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "shell.host-status", StringComparison.Ordinal) && element.Name.EndsWith(", owner", StringComparison.Ordinal)), "the owner role", cancellationToken);
            return app;
        }
        catch
        {
            await app.DisposeAsync();
            throw;
        }
    }
}
