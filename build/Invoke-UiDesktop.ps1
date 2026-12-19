#Requires -Version 7.2
# Dedicated input desktop for keyboard/WinUI tests on a disposable hosted Windows VM.
# Only a non-elevated worker can call this. A protected or non-default desktop is left alone.
[CmdletBinding()]
param([Parameter(Mandatory)][guid]$RunId, [Parameter(Mandatory)][string[]]$Arguments)

$ErrorActionPreference = 'Stop'
$me = [Security.Principal.WindowsIdentity]::GetCurrent()
$expected = 'ag1ci' + $RunId.ToString('N').Substring(0, 10)
$job = Join-Path $PSScriptRoot "../artifacts/hosted/$RunId"
if ($RunId -eq [guid]::Empty -or !$IsWindows -or !(Test-Path -LiteralPath $job -PathType Container) -or
    $me.Name.Split('\')[-1] -cne $expected -or [IO.Path]::GetFileName($env:USERPROFILE) -cne $expected -or
    [Security.Principal.WindowsPrincipal]::new($me).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'An isolated standard account on the hosted VM is required.'
}

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.ComponentModel;
using System.Runtime.InteropServices;

public static class HostedUiDesktop
{
    const int Switch = 0x100;
    const int Read = 1;
    const int CreateWindow = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Startup
    {
        public int Size;
        public string Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Length;
        public IntPtr Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Child { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool GetUserObjectInformation(IntPtr obj, int index, StringBuilder name, int size, out int needed);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, int access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SwitchDesktop(IntPtr desktop);
    [DllImport("user32.dll")]
    static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CreateProcess(string program, StringBuilder command, IntPtr process, IntPtr thread, bool inherit,
        uint flags, IntPtr environment, string cwd, ref Startup info, out Child child);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(IntPtr handle, uint timeout);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    static void Ensure(bool ok, string operation)
    {
        if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error(), operation);
    }

    static string Name(IntPtr desktop)
    {
        var value = new StringBuilder(256);
        Ensure(GetUserObjectInformation(desktop, 2, value, value.Capacity * 2, out _), "Read the current desktop name");
        return value.ToString();
    }

    public static int Run(string name, string executable, string command, string cwd)
    {
        var previous = OpenInputDesktop(0, false, Switch | Read);
        Ensure(previous != IntPtr.Zero, "Open the VM input desktop");
        IntPtr test = IntPtr.Zero;
        bool switched = false;
        try
        {
            if (!String.Equals(Name(previous), "Default", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("An ordinary VM desktop is required.");
            test = CreateDesktop(name, IntPtr.Zero, IntPtr.Zero, 0, Switch | Read | CreateWindow, IntPtr.Zero);
            Ensure(test != IntPtr.Zero, "Create an isolated VM desktop");
            switched = SwitchDesktop(test);
            Ensure(switched, "Activate the VM test desktop");
            var start = new Startup { Size = Marshal.SizeOf<Startup>(), Desktop = name };
            Ensure(CreateProcess(executable, new StringBuilder(command), IntPtr.Zero, IntPtr.Zero, false,
                0x08000000, IntPtr.Zero, cwd, ref start, out Child child), "Start the standard account UI check");
            try
            {
                if (WaitForSingleObject(child.Process, 310 * 60000) != 0)
                    throw new TimeoutException("The test desktop worker did not exit.");
                Ensure(GetExitCodeProcess(child.Process, out int result), "Read the test desktop exit code");
                return result;
            }
            finally
            {
                CloseHandle(child.Thread);
                CloseHandle(child.Process);
            }
        }
        finally
        {
            try
            {
                if (switched)
                {
                    // Restore only our own input switch, never disturb a lock or system prompt.
                    var current = OpenInputDesktop(0, false, Read);
                    Ensure(current != IntPtr.Zero, "Verify the VM test desktop");
                    try
                    {
                        if (Name(current) != name) throw new InvalidOperationException("Input left the test desktop.");
                        Ensure(SwitchDesktop(previous), "Restore the VM desktop");
                    }
                    finally { CloseDesktop(current); }
                }
            }
            finally
            {
                if (test != IntPtr.Zero) CloseDesktop(test);
                CloseDesktop(previous);
            }
        }
    }
}
"@

$exe = Join-Path $PSHOME 'pwsh.exe'
$tokens = @($exe, '-NoProfile', '-NonInteractive', '-WindowStyle', 'Hidden', '-File', (Join-Path $PSScriptRoot 'Invoke-HostedGate.ps1')) + $Arguments
if ($tokens | Where-Object { $_ -match '["\r\n]' -or $_.EndsWith('\') }) { throw 'Invalid gate argument.' }
$line = ($tokens | ForEach-Object { '"' + $_ + '"' }) -join ' '
[HostedUiDesktop]::Run("ag1-$RunId", $exe, $line, (Get-Location).Path)
