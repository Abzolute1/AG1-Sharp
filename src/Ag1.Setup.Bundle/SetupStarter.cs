using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Ag1.Setup.Bundle;

/// <summary>
/// Starts the unpacked <c>ag1s-setup.exe</c> as setup starts its own helpers (CreateProcess, no handle inherited, its own folder as the
/// working directory), waits for it, and answers its exit code.
/// </summary>
internal static class SetupStarter
{
    /// <summary>The exit code of <paramref name="executable"/> run with <paramref name="arguments"/>; null when it could not be started.</summary>
    public static unsafe int? Run(string executable, IReadOnlyList<string> arguments)
    {
        string commandLine = CommandLine.Build(executable, arguments);
        Span<char> line = new char[commandLine.Length + 1];
        commandLine.CopyTo(line);
        line[commandLine.Length] = '\0';
        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW) };
        if (!PInvoke.CreateProcess(executable, ref line, null, null, bInheritHandles: false, PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT, null, Path.GetDirectoryName(executable), in startup, out PROCESS_INFORMATION process))
        {
            return null;
        }

        try
        {
            _ = PInvoke.WaitForSingleObject(process.hProcess, PInvoke.INFINITE);
            uint code;
            return PInvoke.GetExitCodeProcess(process.hProcess, &code) ? unchecked((int)code) : null;
        }
        finally
        {
            PInvoke.CloseHandle(process.hThread);
            PInvoke.CloseHandle(process.hProcess);
        }
    }
}
