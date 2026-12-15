using System.Globalization;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ag1.Setup.Bundle;

/// <summary>
/// <c>AG1Sharp-Setup.exe</c>. Run with no switch of its own it unpacks the carried release into a new, randomly named folder under the
/// user's temp folder (with a small "Preparing" window meanwhile), runs that folder's <c>ag1s-setup.exe</c> with the same arguments,
/// waits for it, deletes the folder and exits with setup's exit code. Run as <c>--extract-to &lt;folder&gt;</c> it only unpacks into
/// that folder (new or empty), opens no window and starts nothing; as a Windows program it has no console, so it reports in its exit
/// code and in one line written to <c>&lt;folder&gt;.log</c> beside the folder.
/// Exit codes of its own: 0 unpacked (headless mode); 1 the release could not be unpacked or setup not started; 2 a malformed command line.
/// </summary>
internal static class Program
{
    /// <summary>The resource name the release zip is embedded under (Ag1.Setup.Bundle.csproj).</summary>
    public const string ReleaseResource = "AG1Sharp.release.zip";

    /// <summary>The setup program the release carries.</summary>
    public const string SetupExecutable = "ag1s-setup.exe";

    private const int Failure = 1;
    private const int Usage = 2;
    private const string Title = "AG1 Sharp setup";

    private static int Main(string[] args)
    {
        BundleArguments parsed = BundleArguments.Parse(args);
        if (parsed.Error is not null)
        {
            return Usage;
        }

        using Stream? release = typeof(Program).Assembly.GetManifestResourceStream(ReleaseResource);
        if (parsed.ExtractTo is { } folder)
        {
            return ExtractOnly(release, folder);
        }

        if (release is null)
        {
            Tell("This copy of AG1Sharp-Setup.exe carries no release (it was built without one), so there is nothing to install.");
            return Failure;
        }

        string temporary;
        try
        {
            temporary = Directory.CreateTempSubdirectory("AG1Sharp-Setup-").FullName;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            Tell($"AG1 Sharp setup could not make a folder to unpack into: {failure.Message}");
            return Failure;
        }

        try
        {
            return Install(release, temporary, parsed.PassThrough);
        }
        finally
        {
            // Setup has exited; a virus scanner may still hold one of its files for a moment, so the delete is tried a few times.
            for (int attempt = 0; !BundleExtractor.Remove(temporary) && attempt < 10; attempt++)
            {
                Task.Delay(TimeSpan.FromMilliseconds(500), TimeProvider.System).Wait();
            }
        }
    }

    private static int Install(Stream release, string temporary, IReadOnlyList<string> arguments)
    {
        try
        {
            using (PreparingWindow.Show())
            {
                _ = BundleExtractor.ExtractToNew(release, temporary);
            }
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Tell($"AG1 Sharp setup could not unpack its files, so nothing was installed.\n\n{failure.Message}");
            return Failure;
        }

        string setup = Path.Combine(temporary, SetupExecutable);
        if (!File.Exists(setup))
        {
            Tell($"The release carried by AG1Sharp-Setup.exe has no {SetupExecutable}, so nothing was installed.");
            return Failure;
        }

        if (SetupStarter.Run(setup, arguments) is not { } exit)
        {
            Tell($"AG1 Sharp setup could not start {SetupExecutable}, so nothing was installed.");
            return Failure;
        }

        return exit;
    }

    private static int ExtractOnly(Stream? release, string folder)
    {
        string log;
        try
        {
            log = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + ".log";
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Usage;
        }

        try
        {
            if (release is null)
            {
                throw new InvalidDataException("This copy of AG1Sharp-Setup.exe carries no release (it was built without one).");
            }

            int files = BundleExtractor.ExtractToNew(release, folder);
            Log(log, string.Create(CultureInfo.InvariantCulture, $"ok: unpacked {files} files to {Path.GetFullPath(folder)}"));
            return 0;
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Log(log, "failed: " + failure.Message);
            return Failure;
        }
    }

    private static void Log(string file, string line)
    {
        try
        {
            File.WriteAllText(file, line + Environment.NewLine);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // The exit code still tells.
        }
    }

    private static void Tell(string message) =>
        _ = PInvoke.MessageBox(HWND.Null, message, Title, MESSAGEBOX_STYLE.MB_OK | MESSAGEBOX_STYLE.MB_ICONERROR | MESSAGEBOX_STYLE.MB_SETFOREGROUND);
}
