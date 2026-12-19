using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Ag1.Desktop.Hosting;

/// <summary>The owner's installed Qwen Image engine. Only Settings starts it. The chat and model cannot run a program.</summary>
internal static class QwenImageProcess
{
    public static ImageServerControl? Controller(string desktop) => QwenImageBundle.Configured(desktop)
        ? new ImageServerControl(stop => StartAsync(desktop, stop)) : null;

    private static async Task<IImageServerProcess> StartAsync(string desktop, CancellationToken stop)
    {
        QwenImageBundle bundle = await QwenImageBundle.VerifyAsync(desktop, stop).ConfigureAwait(false);
        LocalImageListener? server = null;
        try
        {
            stop.ThrowIfCancellationRequested();
            server = Launch(bundle, RandomNumberGenerator.GetInt32(49_152, 65_536));
            var time = TimeProvider.System;
            long began = time.GetTimestamp();
            while (server.Running && time.GetElapsedTime(began) < TimeSpan.FromSeconds(45))
            {
                stop.ThrowIfCancellationRequested();
                if (server.Listening)
                {
                    return server;
                }

                await Task.Delay(TimeSpan.FromMilliseconds(150), time, stop).ConfigureAwait(false);
            }

            throw new InvalidOperationException("The image server did not become ready.");
        }
        catch
        {
            server?.Dispose();
            bundle.Dispose();
            throw;
        }
    }

    private static unsafe LocalImageListener Launch(QwenImageBundle bundle, int port)
    {
        string program = bundle.Executable;
        string bin = Path.GetDirectoryName(program)!;
        char[] command = [.. bundle.CommandLine(port), '\0'];
        // No inherited handles, shell, desktop credentials, user PATH or proxy configuration.
        string environment = string.Join('\0', new[]
        {
            "NO_PROXY=localhost,127.0.0.1",
            "PATH=" + bin + ";" + Environment.SystemDirectory,
            "SystemRoot=" + Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            "TEMP=" + Path.GetTempPath(),
            "TMP=" + Path.GetTempPath(),
        }) + "\0\0";
        STARTUPINFOW startup = default;
        startup.cb = (uint)sizeof(STARTUPINFOW);
        const PROCESS_CREATION_FLAGS Flags = PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW | PROCESS_CREATION_FLAGS.CREATE_SUSPENDED
            | PROCESS_CREATION_FLAGS.CREATE_UNICODE_ENVIRONMENT | PROCESS_CREATION_FLAGS.BELOW_NORMAL_PRIORITY_CLASS;
        PROCESS_INFORMATION process;
        fixed (char* application = program)
        fixed (char* line = command)
        fixed (char* directory = bundle.WorkingDirectory)
        fixed (char* block = environment)
        {
            if (!PInvoke.CreateProcess(application, line, null, null, false, Flags, block, directory, &startup, &process))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }

        return Attach(bundle, process, port);
    }

    private static LocalImageListener Attach(QwenImageBundle bundle, PROCESS_INFORMATION process, int port)
    {
        SafeProcessHandle? child = null;
        LocalImageListener? server = null;
        try
        {
            child = new SafeProcessHandle(process.hProcess, ownsHandle: true);
            server = LocalImageListener.Take(bundle, child, port);
            child = null;
            if (PInvoke.ResumeThread(process.hThread) == uint.MaxValue)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            return server;
        }
        catch
        {
            _ = PInvoke.TerminateProcess(process.hProcess, 1);
            server?.Dispose();
            throw;
        }
        finally
        {
            child?.Dispose();
            PInvoke.CloseHandle(process.hThread);
        }
    }
}
