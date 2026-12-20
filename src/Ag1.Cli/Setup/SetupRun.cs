using System.Globalization;

namespace Ag1.Cli.Setup;

/// <summary>
/// <c>ag1s setup install</c> and <c>ag1s setup uninstall</c> (P8.4 contract 5; plan revision 123,
/// design notes H2). Install, without elevation: refuse a Windows build before 22631 (exit 3); verify the
/// payload against its manifest, writing nothing when it does not match; put it in <c>%LOCALAPPDATA%\Programs\AG1Sharp</c> as one
/// whole; add that directory to the user's <c>PATH</c>; write the uninstall entry; and have the desktop create its Start-menu shortcut.
/// Uninstall undoes each of those, stops the Host first and keeps the data directory.
/// <para>
/// An install is all or nothing for the program's files. It refuses to start while an AG1 program runs from the installation or any
/// folder it works in is a link. The release is copied into a staging folder beside the installation and checked there; only then is it
/// swapped in by two renames on the same volume (the installation aside, the staging folder into its place, the first undone if the
/// second fails), and the earlier version deleted last. A cancel or a failure before the swap deletes the staging folder and leaves the
/// installation untouched; an interrupted run's folders are recognised by their names and put right by the next one. After the swap
/// the program is whole, and the PATH, the uninstall entry and the shortcut follow; a failure there leaves only that item missing.
/// </para>
/// <para>
/// The setup program (<c>ag1s-setup.exe</c>) runs this same class, compiled into it from this folder, and watches it through
/// <see cref="ISetupProgress"/>. A cancel is honoured until the swap.
/// </para>
/// </summary>
internal sealed class SetupRun(ISetupMachine machine, ISetupOutput terminal, string version, ISetupProgress? progress = null, SetupFiles? fileSystem = null)
{
    private const string Desktop = Contracts.Ipc.HostEnvironment.DesktopExecutable;
    private const string Client = Contracts.Ipc.HostEnvironment.CliExecutable;

    private readonly SetupLayout _layout = SetupLayout.For(machine);
    private readonly ISetupProgress _progress = progress ?? NoSetupProgress.Instance;
    private readonly SetupFiles _files = fileSystem ?? SetupFiles.Real;

    public async Task<int> InstallAsync(CancellationToken cancellationToken)
    {
        _progress.Began(SetupStep.CheckWindows, cancellable: true);
        if (Refusal() is { } refused)
        {
            terminal.WriteError(refused.Message);
            return refused.Exit;
        }

        Recover();
        _progress.Ended(SetupStep.CheckWindows, changed: false);
        cancellationToken.ThrowIfCancellationRequested();
        _progress.Began(SetupStep.VerifyPayload, cancellable: true);
        string payload = Path.GetFullPath(machine.PayloadDirectory);
        (IReadOnlyList<string> files, IReadOnlyList<string> problems, string manifestHash) = PayloadManifest.Verify(payload);
        if (problems.Count > 0)
        {
            terminal.WriteError("The payload does not match its manifest, so nothing was installed:\n" + string.Concat(problems.Select(static problem => "  " + problem + "\n")));
            return ExitCodes.Failure;
        }

        _progress.Ended(SetupStep.VerifyPayload, changed: false);
        cancellationToken.ThrowIfCancellationRequested();

        // Everything that can fail happens in the staging folder, before the swap; a cancel or a failure there deletes the staging
        // folder and leaves the installation as it was. The swap is two renames, the second undone if it fails.
        bool replaced = Directory.Exists(_layout.InstallDirectory);
        try
        {
            Stage(payload, [.. files, SetupLayout.ManifestFile], manifestHash, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            _progress.Began(SetupStep.PlaceFiles, cancellable: false);
            await SwapAsync(replaced).ConfigureAwait(false);
        }
        catch
        {
            Discard(_layout.StagingDirectory);
            throw;
        }

        _progress.Ended(SetupStep.PlaceFiles, changed: true);
        if (replaced && !Discard(_layout.OldDirectory))
        {
            terminal.Write($"The earlier version, moved aside to {_layout.OldDirectory}, could not be deleted yet; the next setup deletes it.\n");
        }

        return await RegisterAsync(files.Count + 1).ConfigureAwait(false);
    }

    /// <summary>Why an install cannot start, with its exit code; null when it can. Nothing is changed before it is asked.</summary>
    private (string Message, int Exit)? Refusal()
    {
        if (machine.OsBuild < SetupLayout.MinimumOsBuild)
        {
            return (string.Create(CultureInfo.InvariantCulture, $"AG1 Sharp needs Windows 11 version 23H2 (build {SetupLayout.MinimumOsBuild}) or later; this is build {machine.OsBuild}. Nothing was installed.\n"), ExitCodes.UnsupportedSystem);
        }

        string payload = Path.GetFullPath(machine.PayloadDirectory);
        if (string.Equals(payload.TrimEnd('\\'), Path.GetFullPath(_layout.InstallDirectory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            return ("This copy is the installation itself. Run setup install from an extracted release.\n", ExitCodes.Usage);
        }

        foreach (string folder in (string[])[_layout.InstallDirectory, _layout.StagingDirectory, _layout.OldDirectory])
        {
            if (Path.Exists(folder) && _files.IsReparsePoint(folder))
            {
                return ($"{folder} is a link to another place (a junction or a symbolic link); setup does not install through one. Nothing was changed.\n", ExitCodes.Failure);
            }
        }

        IReadOnlyList<string> running = machine.RunningFrom(_layout.InstallDirectory);
        return running.Count > 0
            ? ($"AG1 Sharp is running from {_layout.InstallDirectory}: {string.Join(", ", running)}. Close AG1 Sharp (ag1s host stop stops the Host) and run setup again. Nothing was changed.\n", ExitCodes.Failure)
            : null;
    }

    /// <summary>
    /// Puts right what an interrupted setup left, recognised by the names only setup gives: an installation moved aside with nothing in
    /// its place is moved back; a staging folder, or an earlier version left beside a whole installation, is deleted.
    /// </summary>
    private void Recover()
    {
        if (!Directory.Exists(_layout.InstallDirectory) && Directory.Exists(_layout.OldDirectory))
        {
            _files.Move(_layout.OldDirectory, _layout.InstallDirectory);
            terminal.Write($"Put back the earlier installation that an interrupted setup had moved aside to {_layout.OldDirectory}.\n");
        }

        if (Directory.Exists(_layout.StagingDirectory))
        {
            _files.DeleteTree(_layout.StagingDirectory);
        }

        if (Directory.Exists(_layout.OldDirectory))
        {
            _files.DeleteTree(_layout.OldDirectory);
        }
    }

    /// <summary>The PATH, the uninstall entry and the shortcut, once the program is whole in its folder.</summary>
    private async Task<int> RegisterAsync(int fileCount)
    {
        _progress.Began(SetupStep.AddToPath, cancellable: false);
        bool pathAdded = AddToPath(_layout.InstallDirectory);
        _progress.Ended(SetupStep.AddToPath, pathAdded);
        _progress.Began(SetupStep.RegisterApp, cancellable: false);
        machine.WriteUninstallEntry(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["DisplayName"] = SetupLayout.DisplayName,
                ["DisplayVersion"] = version,
                ["Publisher"] = SetupLayout.DisplayName,
                ["InstallLocation"] = _layout.InstallDirectory,
                ["UninstallString"] = "\"" + Path.Combine(_layout.InstallDirectory, Client) + "\" setup uninstall",
                ["DisplayIcon"] = Path.Combine(_layout.InstallDirectory, File.Exists(Path.Combine(_layout.InstallDirectory, Desktop)) ? Desktop : Client),
            },
            new Dictionary<string, int>(StringComparer.Ordinal) { ["NoModify"] = 1, ["NoRepair"] = 1 });
        _progress.Ended(SetupStep.RegisterApp, changed: true);

        string desktop = Path.Combine(_layout.InstallDirectory, Desktop);
        _progress.Began(SetupStep.CreateShortcut, cancellable: false);
        int shortcut = File.Exists(desktop) ? await machine.RunAsync(desktop, ["--setup-shortcut", _layout.ShortcutPath], CancellationToken.None).ConfigureAwait(false) : 0;
        if (shortcut == 0)
        {
            _progress.Ended(SetupStep.CreateShortcut, changed: File.Exists(desktop));
        }

        terminal.Write($"Installed {SetupLayout.DisplayName} {version} in {_layout.InstallDirectory} ({fileCount} files).\n");
        terminal.Write(pathAdded ? "Added it to your PATH: open a new terminal to use ag1s.\n" : "It was already on your PATH.\n");
        if (shortcut != 0)
        {
            terminal.WriteError(string.Create(CultureInfo.InvariantCulture, $"The desktop did not create its Start-menu shortcut (exit {shortcut}); everything else is installed.\n"));
            return ExitCodes.Failure;
        }

        return ExitCodes.Success;
    }
    /// <summary>
    /// Undoes the installation. <paramref name="undoHost"/> asks the Host for its share (<c>host.uninstall</c>: its grants, its
    /// profiles and, with <paramref name="purge"/>, its vault), which stops it, and answers false when that was refused; then
    /// the client removes what install made, and with <paramref name="purge"/> the data directory too.
    /// </summary>
    public async Task<int> UninstallAsync(bool purge, Func<bool, CancellationToken, Task<bool>> undoHost, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(undoHost);
        string install = _layout.InstallDirectory;
        if (!await undoHost(purge, cancellationToken).ConfigureAwait(false))
        {
            terminal.WriteError("The Host did not undo its grants, profiles or keys, so nothing was uninstalled.\n");
            return ExitCodes.Failure;
        }
        string desktop = Path.Combine(install, Desktop);
        if (machine.Isolated)
        {
            terminal.Write("An isolated profile has no notification registration of its own; the user's are left alone.\n");
        }
        else if (File.Exists(desktop))
        {
            int unregistered = await machine.RunAsync(desktop, ["--setup-unregister"], cancellationToken).ConfigureAwait(false);
            if (unregistered != 0)
            {
                terminal.WriteError(string.Create(CultureInfo.InvariantCulture, $"The desktop did not unregister its notifications (exit {unregistered}); going on.\n"));
            }
        }

        terminal.Write("ci-shortcut\n");
        bool shortcut = Delete(_layout.ShortcutPath);
        bool path = RemoveFromPath(install);
        bool entry = machine.DeleteUninstallEntry();
        terminal.Write("ci-delete\n");
        int files = await DeleteInstallationAsync(install).ConfigureAwait(false);
        terminal.Write("ci-data\n");
        terminal.Write($"Uninstalled {SetupLayout.DisplayName}: {files} program files{(shortcut ? ", the Start-menu shortcut" : string.Empty)}{(path ? ", the PATH entry" : string.Empty)}{(entry ? ", the uninstall entry" : string.Empty)}.\n");
        if (Directory.Exists(_layout.DataDirectory))
        {
            if (purge)
            {
                Directory.Delete(_layout.DataDirectory, recursive: true);
                terminal.Write($"Deleted your data in {_layout.DataDirectory}.\n");
            }
            else
            {
                terminal.Write($"Kept your data in {_layout.DataDirectory} (sessions, journal, workspace grants' records). Uninstall with --purge to delete it.\n");
            }
        }

        return ExitCodes.Success;
    }

    /// <summary>Whether <paramref name="entry"/> names <paramref name="directory"/>, as Windows compares paths.</summary>
    internal static bool Same(string entry, string directory) =>
        string.Equals(Environment.ExpandEnvironmentVariables(entry.Trim()).TrimEnd('\\'), directory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Copies the release into the staging folder, checks the copy against the manifest, and gives its <c>contained\</c> the toolchain
    /// capability's entry. The installation is not touched; the caller deletes the staging folder when this throws.
    /// </summary>
    private void Stage(string payload, IReadOnlyList<string> files, string manifestHash, CancellationToken cancellationToken)
    {
        string staging = _layout.StagingDirectory;
        _progress.Began(SetupStep.CopyFiles, cancellable: true);
        Directory.CreateDirectory(staging);
        int done = 0;
        foreach (string relative in files.Select(static relative => relative.Replace('/', Path.DirectorySeparatorChar)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string target = Path.Combine(staging, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            _files.Copy(Path.Combine(payload, relative), target);
            _progress.Copied(++done, files.Count);
        }

        (_, IReadOnlyList<string> problems, string copiedHash) = PayloadManifest.Verify(staging);
        if (!string.Equals(copiedHash, manifestHash, StringComparison.Ordinal))
        {
            throw new IOException("The release manifest changed during setup. The installation was not changed.");
        }

        if (problems.Count > 0)
        {
            throw new IOException($"The copy in {staging} does not match the release's manifest ({string.Join("; ", problems)}). The installation was not changed.");
        }

        _progress.Ended(SetupStep.CopyFiles, changed: false);
        string contained = Path.Combine(staging, "contained");
        if (Directory.Exists(contained))
        {
            // The Host refuses to start until containers may read contained\ (S-P3-32); the entry moves with the folder.
            cancellationToken.ThrowIfCancellationRequested();
            _progress.Began(SetupStep.AllowContained, cancellable: true);
            machine.AllowContained(contained);
            _progress.Ended(SetupStep.AllowContained, changed: false);
        }
    }

    /// <summary>
    /// Swaps the staged version in: the installation, if there is one, renamed aside, then the staging folder renamed into its place.
    /// When the second rename fails the first is undone, and the installation is as it was.
    /// </summary>
    private async Task SwapAsync(bool replaced)
    {
        if (replaced)
        {
            await RenameAsync(_layout.InstallDirectory, _layout.OldDirectory).ConfigureAwait(false);
        }

        try
        {
            await RenameAsync(_layout.StagingDirectory, _layout.InstallDirectory).ConfigureAwait(false);
        }
        catch (Exception failure) when (replaced && failure is IOException or UnauthorizedAccessException)
        {
            try
            {
                _files.Move(_layout.OldDirectory, _layout.InstallDirectory);
            }
            catch (Exception restore) when (restore is IOException or UnauthorizedAccessException)
            {
                throw new IOException($"The new version could not be put in place ({failure.Message}), and the earlier version, whole, is still in {_layout.OldDirectory}. Run setup again: it puts the earlier version back first.", restore);
            }

            throw;
        }
    }

    /// <summary>The tries a swap's rename gets, and the pause after each failed one: about two seconds in all.</summary>
    internal static readonly TimeSpan[] RenamePauses = [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(300), TimeSpan.FromMilliseconds(600), TimeSpan.FromMilliseconds(1000)];

    /// <summary>
    /// Renames a folder, tried again a few times over about two seconds when Windows refuses it for a sharing violation or access
    /// denied: right after hundreds of files are written, or AG1 was closed, a virus scanner or the indexer may hold one of them for a
    /// moment. Any other failure, and the last of these, is thrown as it came.
    /// </summary>
    private async Task RenameAsync(string from, string to)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                _files.Move(from, to);
                return;
            }
            catch (Exception failure) when (attempt < RenamePauses.Length && IsPassing(failure))
            {
                await _files.PauseAsync(RenamePauses[attempt]).ConfigureAwait(false);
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

    /// <summary>Deletes a folder setup made, by its name only, never through a link; false when it could not (it is then left for the next setup).</summary>
    private bool Discard(string folder)
    {
        try
        {
            if (Directory.Exists(folder) && !_files.IsReparsePoint(folder))
            {
                _files.DeleteTree(folder);
            }

            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
    private bool AddToPath(string directory)
    {
        string current = machine.ReadUserPath() ?? string.Empty;
        string[] entries = current.Split(';', StringSplitOptions.RemoveEmptyEntries);
        if (entries.Any(entry => Same(entry, directory)))
        {
            return false;
        }

        machine.WriteUserPath(string.Join(';', [.. entries, directory]));
        return true;
    }

    private bool RemoveFromPath(string directory)
    {
        if (machine.ReadUserPath() is not { } current)
        {
            return false;
        }

        string[] entries = current.Split(';', StringSplitOptions.RemoveEmptyEntries);
        string[] kept = [.. entries.Where(entry => !Same(entry, directory))];
        if (kept.Length == entries.Length)
        {
            return false;
        }

        machine.WriteUserPath(string.Join(';', kept));
        return true;
    }

    private async Task<int> DeleteInstallationAsync(string install)
    {
        if (!Directory.Exists(install))
        {
            return 0;
        }

        string running = Path.GetFullPath(machine.ProcessPath);
        int deleted = 0;
        bool self = false;
        foreach (string file in Directory.EnumerateFiles(install, "*", SearchOption.AllDirectories).ToList())
        {
            if (string.Equals(Path.GetFullPath(file), running, StringComparison.OrdinalIgnoreCase))
            {
                self = true;
                continue;
            }

            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Delete(file);
                    if (attempt > 0)
                    {
                        terminal.Write("ci-released\n");
                    }

                    break;
                }
                catch (Exception failure) when (attempt < RenamePauses.Length && IsPassing(failure))
                {
                    terminal.Write("ci-filelocked " + (Path.GetExtension(file) switch
                    {
                        ".exe" => "ci-executable",
                        ".dll" => "ci-library",
                        _ => "ci-manifest",
                    }) + "\n");
                    await _files.PauseAsync(RenamePauses[attempt]).ConfigureAwait(false);
                }
            }

            deleted++;
        }

        foreach (string directory in Directory.EnumerateDirectories(install, "*", SearchOption.AllDirectories).OrderByDescending(static directory => directory.Length).ToList())
        {
            try
            {
                Directory.Delete(directory);
            }
            catch (Exception failure) when (IsPassing(failure))
            {
                terminal.Write("ci-directorylocked\n");
                throw;
            }
        }

        if (self)
        {
            terminal.Write("ci-selfdelete\n");
            machine.DeleteWhenExited(running, install);
            return deleted + 1;
        }

        Directory.Delete(install);
        return deleted;
    }

    private static bool Delete(string file)
    {
        if (!File.Exists(file))
        {
            return false;
        }

        File.Delete(file);
        return true;
    }
}
