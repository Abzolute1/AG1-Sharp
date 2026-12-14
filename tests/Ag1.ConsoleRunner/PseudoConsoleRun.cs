using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// Every call below goes to kernel32, which is looked for in System32 only.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace Ag1.ConsoleRunner;

/// <summary>One process run under a pseudoconsole of its own (<c>CreatePseudoConsole</c>).</summary>
internal static partial class PseudoConsoleRun
{
    private const uint ExtendedStartupInfoPresent = 0x0008_0000;
    private const uint CreateUnicodeEnvironment = 0x0000_0400;
    private const nint PseudoConsoleAttribute = 0x0002_0016;
    private const uint Infinite = 0xFFFF_FFFF;
    private const int UseStdHandles = 0x0000_0100;

    /// <summary>
    /// Runs <paramref name="executable"/> and copies its output, typing <paramref name="typed"/> into its console when given;
    /// its exit code, or null with the reason it did not start.
    /// </summary>
    public static unsafe int? Run(string executable, IReadOnlyList<string> arguments, Stream output, string? typed, out string? failure)
    {
        failure = null;
        bool inputMade = CreatePipe(out SafeFileHandle inputRead, out SafeFileHandle inputWrite, 0, 0);
        bool outputMade = CreatePipe(out SafeFileHandle outputRead, out SafeFileHandle outputWrite, 0, 0);
        using (inputRead)
        using (inputWrite)
        using (outputRead)
        using (outputWrite)
        {
            if (!inputMade || !outputMade)
            {
                failure = $"CreatePipe failed ({Marshal.GetLastPInvokeError()})";
                return null;
            }

            int created = CreatePseudoConsole(new Coord(200, 50), inputRead, outputWrite, 0, out nint console);

            // The pseudoconsole has its own copies of its ends of the pipes.
            inputRead.Dispose();
            outputWrite.Dispose();
            if (created != 0)
            {
                failure = $"CreatePseudoConsole failed (0x{created:X8})";
                return null;
            }

            // The pseudoconsole writes until it is closed; its output is read the whole time, so that it never blocks.
            var copying = new Thread(() => Copy(outputRead, output)) { IsBackground = true };
            copying.Start();

            // What is typed waits in the console's input until the program reads it, as keys typed ahead do.
            if (typed is not null)
            {
                var typing = new Thread(() => Type(inputWrite, typed)) { IsBackground = true };
                typing.Start();
            }
            try
            {
                return Start(executable, arguments, console, out failure);
            }
            finally
            {
                ClosePseudoConsole(console);
                copying.Join(TimeSpan.FromSeconds(10));
            }
        }
    }

    private static unsafe int? Start(string executable, IReadOnlyList<string> arguments, nint console, out string? failure)
    {
        failure = null;
        nint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);
        nint list = Marshal.AllocHGlobal(size);
        try
        {
            if (!InitializeProcThreadAttributeList(list, 1, 0, ref size) || !UpdateProcThreadAttribute(list, 0, PseudoConsoleAttribute, console, nint.Size, 0, 0))
            {
                failure = $"the attribute list could not be made ({Marshal.GetLastPInvokeError()})";
                return null;
            }

            // Standard handles of its own, none: otherwise the child would take this process's redirected ones and not
            // the pseudoconsole's (measured: with this process's input redirected, the child saw both redirected).
            var startup = new StartupInfoEx { Cb = sizeof(StartupInfoEx), Flags = UseStdHandles, AttributeList = list };
            char[] commandLine = [.. CommandLine(executable, arguments), '\0'];
            ProcessInformation process;
            bool started;
            fixed (char* line = commandLine)
            {
                started = CreateProcessW(executable, line, 0, 0, false, ExtendedStartupInfoPresent | CreateUnicodeEnvironment, 0, null, &startup, &process);
            }

            if (!started)
            {
                failure = $"'{executable}' could not be started ({Marshal.GetLastPInvokeError()})";
                return null;
            }

            using var processHandle = new SafeProcessHandle(process.Process, ownsHandle: true);
            using var threadHandle = new SafeProcessHandle(process.Thread, ownsHandle: true);
            WaitForSingleObject(processHandle, Infinite);
            return GetExitCodeProcess(processHandle, out uint code) ? (int)code : NotStartedCode(out failure);
        }
        finally
        {
            DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
        }
    }

    private static int? NotStartedCode(out string failure)
    {
        failure = $"the exit code could not be read ({Marshal.GetLastPInvokeError()})";
        return null;
    }

    private static unsafe void Type(SafeFileHandle input, string typed)
    {
        // Written by WriteFile and not through a stream, whose disposal would close the pipe: a pseudoconsole whose input
        // closes ends its programs (measured: the client exited 0xC000013A at once).
        byte[] bytes = Encoding.UTF8.GetBytes(typed);
        int offset = 0;
        fixed (byte* start = bytes)
        {
            while (offset < bytes.Length && WriteFile(input, start + offset, bytes.Length - offset, out int written, 0) && written > 0)
            {
                offset += written;
            }
        }
    }

    private static void Copy(SafeFileHandle from, Stream to)
    {
        using var reader = new FileStream(from, FileAccess.Read, bufferSize: 0);
        byte[] buffer = new byte[4096];
        try
        {
            int read;
            while ((read = reader.Read(buffer)) > 0)
            {
                to.Write(buffer, 0, read);
                to.Flush();
            }
        }
        catch (IOException)
        {
            // The pseudoconsole was closed: there is nothing more to copy.
        }
    }

    /// <summary>The command line Windows' own parsing turns back into <paramref name="arguments"/>.</summary>
    internal static string CommandLine(string executable, IReadOnlyList<string> arguments)
    {
        var line = new StringBuilder(Quote(executable));
        foreach (string argument in arguments)
        {
            line.Append(' ').Append(Quote(argument));
        }

        return line.ToString();
    }

    private static string Quote(string argument)
    {
        if (argument.Length > 0 && !argument.AsSpan().ContainsAny(" \t\""))
        {
            return argument;
        }

        var quoted = new StringBuilder("\"");
        int backslashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            quoted.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes).Append(c);
            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Coord(short x, short y)
    {
        public readonly short X = x;
        public readonly short Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public int Cb;
        public nint Reserved;
        public nint Desktop;
        public nint Title;
        public int X;
        public int Y;
        public int XSize;
        public int YSize;
        public int XCountChars;
        public int YCountChars;
        public int FillAttribute;
        public int Flags;
        public short ShowWindow;
        public short Reserved2;
        public nint Reserved3;
        public nint StdInput;
        public nint StdOutput;
        public nint StdError;
        public nint AttributeList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process;
        public nint Thread;
        public int ProcessId;
        public int ThreadId;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool WriteFile(SafeFileHandle file, byte* buffer, int count, out int written, nint overlapped);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, nint attributes, int size);

    [LibraryImport("kernel32.dll")]
    private static partial int CreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out nint console);

    [LibraryImport("kernel32.dll")]
    private static partial void ClosePseudoConsole(nint console);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint previous, nint returned);

    [LibraryImport("kernel32.dll")]
    private static partial void DeleteProcThreadAttributeList(nint list);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool CreateProcessW(string application, char* commandLine, nint processAttributes, nint threadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint flags, nint environment, string? directory, StartupInfoEx* startup, ProcessInformation* information);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(SafeProcessHandle handle, out uint code);
}
