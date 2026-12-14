using System.Text.RegularExpressions;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// Refuses process-termination commands from an agent's generic shell. This is a model-safety
/// guard, not the containment boundary: Windows containment still limits what a tool process can
/// affect. AG1 owns the lifecycle of commands it starts, so a model must stop an AG1 background
/// command with <c>job</c> action <c>stop</c>; a foreground command ends through its timeout or
/// cancellation. Letting a model enumerate and kill OS processes can affect work outside its call.
/// </summary>
internal static partial class ProcessControlPolicy
{
    /// <summary>The structured receipt value for a command refused before a process starts.</summary>
    public const string Blocked = "process-control";

    /// <summary>
    /// Catches customary Windows process-termination forms, including the PowerShell aliases
    /// Qwen commonly reaches for after a hung Node command. The policy is deliberately broad:
    /// shell is not the mechanism for stopping a process AG1 owns.
    /// </summary>
    public static bool IsRefused(string command) => TerminationCommand().IsMatch(command);

    [GeneratedRegex(@"(?<![\p{L}\p{N}_.-])(?:stop-process|spps|taskkill(?:\.exe)?|tskill|pskill|pkill|killall|kill)(?![\p{L}\p{N}_.-])|(?<![\p{L}\p{N}_.-])(?:wmic\s+process\b[^\r\n]*\bterminate\b|sc(?:\.exe)?\s+stop\b|net\s+stop\b)|(?>\$?[\p{L}_][\p{L}\p{N}_]*\s*\.\s*)kill\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex TerminationCommand();
}
