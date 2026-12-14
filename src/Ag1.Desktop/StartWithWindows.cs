using Microsoft.Win32;

namespace Ag1.Desktop;

/// <summary>
/// "Start with Windows" (Settings → General, 2026-12-03): one value under the current user's Run key naming this copy of AG1 Sharp, added
/// when the owner turns it on and removed when they turn it off. Nothing else at sign-in is touched.
/// </summary>
internal static class StartWithWindows
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AG1 Sharp";

    /// <summary>Whether this copy starts when the owner signs in to Windows.</summary>
    public static bool IsOn()
    {
        try
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(RunKey);
            return run?.GetValue(ValueName) is string command && Environment.ProcessPath is { } path && command.Contains(path, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception unreadable) when (unreadable is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>Starts this copy at sign-in, or no longer; false when Windows refused, which leaves it as it was.</summary>
    public static bool Set(bool on)
    {
        try
        {
            using RegistryKey run = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (on && Environment.ProcessPath is { } path)
            {
                run.SetValue(ValueName, "\"" + path + "\"", RegistryValueKind.String);
            }
            else
            {
                run.DeleteValue(ValueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception refused) when (refused is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}
