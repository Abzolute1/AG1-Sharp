using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The environment of a contained child, built from nothing (design spec §7.8 step 2, SI-04). No variable of
/// the Host is inherited: the block holds only the allowlisted names, and every profile and temporary directory
/// variable points into the session scratch directory.
/// </summary>
internal static partial class ChildEnvironmentBlock
{
    /// <summary>The most variables a launch may add (plan revision 107, design notes C6).</summary>
    public const int MaxAdded = 32;

    /// <summary>The longest value a launch may add, in characters.</summary>
    public const int MaxAddedValueLength = 8192;

    /// <summary>
    /// The machine's own folders by their standard variables (audit 2026-12-02, T1): no secret, and without them NuGet and
    /// other toolchains that read them fail on a null path (measured: <c>Value cannot be null (Parameter 'path1')</c>).
    /// Declared before <see cref="Allowlisted"/>, which is initialised from it.
    /// </summary>
    private static readonly string[] MachineFolders =
        ["SystemDrive", "ProgramFiles", "ProgramFiles(x86)", "ProgramW6432", "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432", "ProgramData", "ALLUSERSPROFILE"];

    /// <summary>The names of the allowlisted block, which no added variable may replace.</summary>
    public static readonly IReadOnlySet<string> Allowlisted = new HashSet<string>(
        ["SystemRoot", "windir", "ComSpec", "PSModulePath", "PATHEXT", "NUMBER_OF_PROCESSORS", "PROCESSOR_ARCHITECTURE", "OS", "PATH", "USERPROFILE", "HOME",
            "APPDATA", "LOCALAPPDATA", "TEMP", "TMP", "AG1S_TIER", "AG1S_SESSION", .. MachineFolders, .. ToolchainVariables.Names],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Why <paramref name="added"/> cannot be added to a child's environment, or null when it can.</summary>
    public static string? Refusal(IReadOnlyDictionary<string, string>? added)
    {
        if (added is null)
        {
            return null;
        }

        if (added.Count > MaxAdded)
        {
            return "A launch may add at most 32 variables.";
        }

        foreach (KeyValuePair<string, string> variable in added)
        {
            if (!AddedName().IsMatch(variable.Key))
            {
                return "An added variable's name must be a letter or underscore, then up to 63 letters, digits or underscores.";
            }

            if (Allowlisted.Contains(variable.Key) || variable.Key.StartsWith("AG1S_", StringComparison.OrdinalIgnoreCase))
            {
                return "An added variable may not replace one the child's environment already sets, nor start with AG1S_.";
            }

            if (variable.Value is null || variable.Value.Length > MaxAddedValueLength || variable.Value.Contains('\0', StringComparison.Ordinal))
            {
                return "An added variable's value must be at most 8,192 characters and hold no NUL.";
            }
        }

        return null;
    }

    /// <summary>The variables, by name.</summary>
    public static SortedDictionary<string, string> Variables(
        ContainmentTier tier,
        SessionId sessionId,
        ScratchDirectories scratch,
        IReadOnlyList<string> searchDirectories,
        IReadOnlyDictionary<string, string>? added = null,
        IReadOnlyDictionary<string, string>? toolchains = null)
    {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["SystemRoot"] = windows,
            ["windir"] = windows,
            ["ComSpec"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"),
            // The redirected profile has no per-user module index. Resolve built-in PowerShell
            // commands from the system installation without importing the caller's search path.
            ["PSModulePath"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "Modules"),
            ["PATHEXT"] = ".COM;.EXE;.BAT;.CMD",
            ["NUMBER_OF_PROCESSORS"] = Environment.ProcessorCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["PROCESSOR_ARCHITECTURE"] = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "ARM64" : "AMD64",
            ["OS"] = "Windows_NT",
            ["PATH"] = string.Join(';', searchDirectories),
            ["USERPROFILE"] = scratch.Profile,
            ["HOME"] = scratch.Profile,
            ["APPDATA"] = scratch.Roaming,
            ["LOCALAPPDATA"] = scratch.Local,
            ["TEMP"] = scratch.Temp,
            ["TMP"] = scratch.Temp,
            ["AG1S_TIER"] = "T" + ((int)tier).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["AG1S_SESSION"] = sessionId.ToString(),
            ["SystemDrive"] = Path.GetPathRoot(windows)!.TrimEnd('\\'),
            ["ProgramFiles"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            ["ProgramFiles(x86)"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            ["ProgramW6432"] = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            ["CommonProgramFiles"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            ["CommonProgramFiles(x86)"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            ["CommonProgramW6432"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            ["ProgramData"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            ["ALLUSERSPROFILE"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        };
        foreach (KeyValuePair<string, string> variable in toolchains ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            variables.Add(variable.Key, variable.Value);
        }

        foreach (KeyValuePair<string, string> variable in added ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            // Refusal() was asked first, so this adds and never replaces.
            variables.Add(variable.Key, variable.Value);
        }

        return variables;
    }

    /// <summary>The block as the operating system wants it: <c>name=value</c> strings in name order, each ended by NUL, and one more NUL.</summary>
    public static string Build(SortedDictionary<string, string> variables)
    {
        var block = new StringBuilder();
        foreach (KeyValuePair<string, string> variable in variables)
        {
            block.Append(variable.Key).Append('=').Append(variable.Value).Append('\0');
        }

        return block.Append('\0').ToString();
    }

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]{0,63}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AddedName();
}
