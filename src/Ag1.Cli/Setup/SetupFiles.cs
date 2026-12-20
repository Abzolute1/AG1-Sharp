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
}
