# Only for disposable GitHub-hosted Windows machines. A 920 x 600 installer at
# 200% needs 1840 x 1200 plus non-client space and the taskbar. Select a mode
# advertised by this adapter for this session only. Never write display settings.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or
    $env:RUNNER_OS -ne 'Windows' -or $env:GITHUB_RUN_ID -notmatch '^[0-9]+$' -or
    $env:GITHUB_WORKSPACE -ne (Split-Path -Parent $PSScriptRoot) -or
    ![Environment]::UserInteractive -or [Diagnostics.Process]::GetCurrentProcess().SessionId -eq 0) {
    throw 'Only a disposable Actions Windows test session may use this script.'
}
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class HostedDisplay
{
    // Win32 DEVMODEW. Use the full mode returned by EnumDisplaySettingsW.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct Mode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(72)] public uint Fields;
        [FieldOffset(168)] public uint Bits;
        [FieldOffset(172)] public uint Width;
        [FieldOffset(176)] public uint Height;
        public override string ToString() => Width + "x" + Height;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnumDisplaySettingsW(IntPtr device, int index, ref Mode mode);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int ChangeDisplaySettingsW(ref Mode mode, uint flags);

    private static Mode Current()
    {
        var mode = new Mode { Size = 220 };
        if (!EnumDisplaySettingsW(IntPtr.Zero, -1, ref mode)) throw new InvalidOperationException("No display mode.");
        return mode;
    }

    public static string Prepare()
    {
        Mode active = Current();
        string report = "Windows test session " + active;
        if (active.Width >= 1920 && active.Height >= 1300) return report;
        var choices = new List<Mode>();
        for (int i = 0; i < 1024; i++)
        {
            var mode = new Mode { Size = 220 };
            if (!EnumDisplaySettingsW(IntPtr.Zero, i, ref mode)) break;
            if (mode.Bits >= 32 && mode.Width >= 1920 && mode.Height >= 1300) choices.Add(mode);
        }
        choices.Sort((a,b) => (a.Width * a.Height).CompareTo(b.Width * b.Height));
        foreach (var candidate in choices)
        {
            var mode = candidate;
            mode.Fields = 0x80000 | 0x100000; // DM_PELSWIDTH and DM_PELSHEIGHT
            if (ChangeDisplaySettingsW(ref mode, 2) == 0 && ChangeDisplaySettingsW(ref mode, 0) == 0)
                return report + " adjusted to " + Current();
        }
        return report + " unchanged, supported large modes " + choices.Count;
    }
}
"@
[HostedDisplay]::Prepare()
