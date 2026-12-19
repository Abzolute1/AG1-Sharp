using System.Text.RegularExpressions;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// The small set of shell actions that a command running with the owner's ordinary Windows account must still not
/// perform. This is a pre-start safety policy for T4, not a replacement for Windows access checks: it prevents an
/// agent from requesting UAC, probing credential stores, or using recognisably machine-wide destructive commands.
/// </summary>
internal static partial class HostControlShellPolicy
{
    /// <summary>The structured receipt value for a command refused before a process starts.</summary>
    public const string Blocked = "host-control-safety";

    /// <summary>Why a command may not start in T4; null when it does not request a protected action.</summary>
    public static string? Refusal(string command) =>
        ElevationRequest().IsMatch(command) ? "AG1 runs Full access commands with your existing non-elevated Windows token and never requests UAC or administrator credentials; nothing was started."
        : CredentialStore().IsMatch(command) ? "AG1 does not let a Full access shell command read, write or enumerate a credential or secret store; nothing was started."
        : MachineWideDestruction().IsMatch(command) ? "AG1 does not let a Full access shell command perform a clearly destructive machine-wide operation; nothing was started."
        : null;

    // Direct invocations and PowerShell's explicit UAC verb. A non-elevated CreateProcess also fails an executable
    // whose manifest requires elevation; this stops commands that would otherwise put up the UAC credential picker.
    [GeneratedRegex("(?<![\\p{L}\\p{N}_.-])runas(?:\\.exe)?\\b|\\b(?:start-process|start)\\b(?:(?![;\\r\\n]).)*\\b(?:-verb(?:\\s|:)+['\\\"]?runas['\\\"]?|/runas\\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex ElevationRequest();

    // Windows Credential Manager and the common token-printing command forms. The harness's own vault remains
    // reachable only through its host-mediated operations, whose redaction and approval rules are unchanged.
    [GeneratedRegex("(?<![\\p{L}\\p{N}_.-])(?:cmdkey|vaultcmd|keymgr|credentialmanager|get-storedcredential|get-credential)(?:\\.exe)?\\b|\\brundll32(?:\\.exe)?\\s+keymgr\\.dll\\b|\\bgit(?:\\.exe)?\\s+credential\\b|\\bgh(?:\\.exe)?\\s+auth\\s+token\\b|\\baz(?:\\.cmd|\\.exe)?\\s+account\\s+get-access-token\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CredentialStore();

    // Keep normal workspace deletion and renames available. This only matches disk/boot/service actions or deletion
    // explicitly aimed at a machine root or protected system tree.
    [GeneratedRegex("(?<![\\p{L}\\p{N}_.-])(?:clear-disk|initialize-disk|format-volume|diskpart|bcdedit|vssadmin|wbadmin|shutdown|restart-computer|stop-computer|new-service|set-service)(?:\\.exe)?\\b|\\bsc(?:\\.exe)?\\s+(?:create|config|delete)\\b|\\bcipher\\s+/w\\b|\\bwevtutil(?:\\.exe)?\\s+cl\\b|\\b(?:reg(?:\\.exe)?\\s+(?:add|delete)|new-item|set-itemproperty|remove-itemproperty)\\b(?:(?![;\\r\\n]).)*\\b(?:hklm|hkey_local_machine)(?::|[\\\\/]|\\b)|\\b(?:remove-item|del|erase|rmdir|rd)\\b(?:(?![;\\r\\n]).)*(?:\\b[a-z]:[\\\\/]?(?=[\\s'\";|&]|$)|[a-z]:[\\\\/](?:windows|program\\s+files(?:\\s*\\(x86\\))?|programdata)(?:[\\\\/\\s'\";|&]|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MachineWideDestruction();
}
