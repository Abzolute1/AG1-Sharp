namespace Ag1.Host.Tests.Mcp;

/// <summary>The fixture's log of what it received, waited on without a clock: a test advances its own only once the server has read a line.</summary>
internal static class McpLog
{
    /// <summary>Completes when the file at <paramref name="path"/> holds <paramref name="text"/>; at once if it does already.</summary>
    public static async Task ContainsAsync(string path, string text)
    {
        var found = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path)) { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName };
        void Check()
        {
            if (Holds(path, text))
            {
                found.TrySetResult();
            }
        }

        watcher.Changed += (_, _) => Check();
        watcher.Created += (_, _) => Check();
        watcher.EnableRaisingEvents = true;
        Check();
        await found.Task.WaitAsync(TimeSpan.FromSeconds(90), TestContext.Current.CancellationToken);
    }

    private static bool Holds(string path, string text)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd().Contains(text, StringComparison.Ordinal);
        }
        catch (Exception unreadable) when (unreadable is FileNotFoundException or DirectoryNotFoundException or IOException)
        {
            return false;
        }
    }
}
