namespace Ag1.Cli.Setup;

/// <summary>
/// The file operations an install makes, one place each, so that its tests can make any one of them fail and see what is left: a file
/// copied into the staging folder, a folder renamed, a folder setup made deleted. The real ones are .NET's own.
/// </summary>
internal class SetupFiles
{
    /// <summary>The real file system.</summary>
    public static SetupFiles Real { get; } = new();

    /// <summary>Copies <paramref name="from"/> to <paramref name="to"/>, which must not exist yet.</summary>
    public virtual void Copy(string from, string to) => File.Copy(from, to, overwrite: false);

    /// <summary>Renames the folder <paramref name="from"/> to <paramref name="to"/>, on the same volume, in one step.</summary>
    public virtual void Move(string from, string to) => Directory.Move(from, to);

    /// <summary>
    /// Deletes <paramref name="directory"/> and everything in it. A link inside it is removed as a link; what it points to is never
    /// entered (.NET's recursive delete does not follow reparse points).
    /// </summary>
    public virtual void DeleteTree(string directory) => Directory.Delete(directory, recursive: true);

    /// <summary>Deletes an installed file.</summary>
    public virtual void DeleteFile(string file) => File.Delete(file);

    /// <summary>Waits <paramref name="span"/> before retrying an interrupted rename or removal.</summary>
    public virtual Task PauseAsync(TimeSpan span) => Task.Delay(span, TimeProvider.System, CancellationToken.None);

    /// <summary>Whether <paramref name="path"/>, which exists, is a reparse point: a junction, a symbolic link or a mount point.</summary>
    public virtual bool IsReparsePoint(string path) => File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint);

    /// <summary>Pauses before retrying a rename or removal, about two seconds in all.</summary>
    internal static readonly TimeSpan[] RetryPauses = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(600), TimeSpan.FromMilliseconds(1000)];

    /// <summary>
    /// Windows can keep an image mapped briefly after a process exits. Retry only transient lock errors.
    /// Any other failure and the last failed attempt propagate unchanged.
    /// </summary>
    internal async Task RetryLockedAsync(Action change)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                change();
                return;
            }
            catch (Exception failure) when (attempt < RetryPauses.Length && IsPassing(failure))
            {
                await PauseAsync(RetryPauses[attempt]).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Whether <paramref name="failure"/> is one a held handle gives: access denied, or a sharing or lock violation.</summary>
    internal static bool IsPassing(Exception failure) => failure switch
    {
        UnauthorizedAccessException => true,
        IOException io => (io.HResult & 0xFFFF) is 5 or 32 or 33,
        _ => false,
    };

    /// <summary>Removes the installation without following directory links. Leave the running client for cleanup on exit.</summary>
    internal async Task<int> DeleteInstallationAsync(string install, ISetupMachine machine)
    {
        if (!Directory.Exists(install))
        {
            return 0;
        }

        // Never walk into a linked folder in the installed tree, even to count its contents.
        int count = Directory.EnumerateFiles(install, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint,
        }).Count();
        string running = Path.GetFullPath(machine.ProcessPath);
        bool self = false;
        foreach (string directory in Directory.GetDirectories(install))
        {
            // DeleteTree removes a nested junction as a link, without traversing it.
            await RetryLockedAsync(() => DeleteTree(directory)).ConfigureAwait(false);
        }

        // Keep the registered uninstaller until its other files have been removed.
        foreach (string file in Directory.GetFiles(install).OrderBy(static file => string.Equals(Path.GetFileName(file), Contracts.Ipc.HostEnvironment.CliExecutable, StringComparison.OrdinalIgnoreCase)))
        {
            if (string.Equals(Path.GetFullPath(file), running, StringComparison.OrdinalIgnoreCase))
            {
                self = true;
                continue;
            }

            await RetryLockedAsync(() => DeleteFile(file)).ConfigureAwait(false);
        }

        if (self)
        {
            machine.DeleteWhenExited(running, install);
        }
        else
        {
            await RetryLockedAsync(() => Directory.Delete(install)).ConfigureAwait(false);
        }

        return count;
    }
}
