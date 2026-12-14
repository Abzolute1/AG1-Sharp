using System.CommandLine;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;

namespace Ag1.Probe;

/// <summary>
/// <c>stat --path &lt;path&gt;</c>: for the path and each folder above it, from the volume root down, asks the three
/// questions toolchains ask of a path (audit 2026-12-02, W): its attributes by name (what Node's <c>lstat</c>, git's
/// <c>stat</c> and <c>cmd</c>'s <c>cd</c> ask), a handle for reading its attributes, and a list of its entries. Prints
/// <c>STAT &lt;path&gt; attributes:&lt;0|error&gt; open:&lt;0|error&gt; list:&lt;0|error&gt;</c> per folder, then
/// <c>FINAL &lt;final path&gt;</c> or <c>FINAL error:&lt;error&gt;</c> for the path itself, opened with no access as
/// libuv's real-path call opens it. Exit code 0 when every folder's attributes were read, 1 otherwise.
/// </summary>
internal static unsafe class StatCommand
{
    private const uint ReadAttributes = 0x0080;

    public static Command Create()
    {
        var path = new Option<string>("--path") { Description = "The path whose folders are asked about.", Required = true };
        var command = new Command("stat", "Ask for the attributes of a path and of each folder above it.");
        command.Options.Add(path);
        command.SetAction(parseResult => Run(parseResult.GetValue(path)!));
        return command;
    }

    private static int Run(string path)
    {
        bool every = true;
        foreach (string folder in Chain(Path.GetFullPath(path)))
        {
            uint attributes = Attributes(folder);
            every &= attributes == 0;
            Console.Out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"STAT {folder} attributes:{attributes} open:{Open(folder, ReadAttributes)} list:{List(folder)}"));
        }

        Console.Out.WriteLine(FinalPath(path));
        return every ? 0 : 1;
    }

    /// <summary>The volume root, each folder below it on the way, and the path itself.</summary>
    private static List<string> Chain(string full)
    {
        var chain = new List<string>();
        for (string? current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            chain.Add(current);
        }

        chain.Reverse();
        return chain;
    }

    /// <summary>GetFileAttributesExW, which <see cref="File.GetAttributes(string)"/> calls; its error as the Win32 code.</summary>
    private static uint Attributes(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (uint)error.HResult & 0xFFFF;
        }
    }

    private static uint Open(string path, uint rights)
    {
        using SafeFileHandle handle = OpenHandle(path, rights);
        return handle.IsInvalid ? Error() : 0;
    }

    private static SafeFileHandle OpenHandle(string path, uint rights) => PInvoke.CreateFile(
        path,
        rights,
        FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
        null,
        FILE_CREATION_DISPOSITION.OPEN_EXISTING,
        FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS,
        null);

    private static uint List(string path)
    {
        try
        {
            using IEnumerator<string> entries = Directory.EnumerateFileSystemEntries(path).GetEnumerator();
            _ = entries.MoveNext();
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return (uint)error.HResult & 0xFFFF;
        }
    }

    private static string FinalPath(string path)
    {
        using SafeFileHandle handle = OpenHandle(Path.GetFullPath(path), 0);
        if (handle.IsInvalid)
        {
            return string.Create(CultureInfo.InvariantCulture, $"FINAL error:{Error()}");
        }

        Span<char> buffer = stackalloc char[1024];
        uint length;
        fixed (char* text = buffer)
        {
            length = PInvoke.GetFinalPathNameByHandle(new HANDLE(handle.DangerousGetHandle()), text, (uint)buffer.Length, GETFINALPATHNAMEBYHANDLE_FLAGS.FILE_NAME_NORMALIZED);
        }

        return length is 0 or > 1023 ? string.Create(CultureInfo.InvariantCulture, $"FINAL error:{Error()}") : "FINAL " + new string(buffer[..(int)length]);
    }

    private static uint Error() => (uint)Marshal.GetLastPInvokeError();
}
