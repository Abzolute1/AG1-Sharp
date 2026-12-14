using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One toolchain in Folders and tools (v11, stage D), as <c>toolchain.detect</c> found it or <c>toolchain.list</c> holds it: its kind in
/// words, its folder, and "Allow" or "Remove"; one the Host would refuse says why in words instead.
/// </summary>
/// <param name="Kind">What it is, as the Host names it: <c>dotnet</c>, <c>node</c>, <c>python</c>, <c>git</c>, <c>nuget-packages</c>, or empty for a grant not detected.</param>
/// <param name="Path">Its folder.</param>
/// <param name="Granted">Whether every container may use it now.</param>
/// <param name="Refusal">Why the Host would refuse it, in its words; null when it would not.</param>
/// <param name="CanChange">Whether this window may allow or remove it: an owner's.</param>
public sealed record ToolchainRow(string Kind, string Path, bool Granted, string? Refusal, bool CanChange)
{
    /// <summary>Its name in words.</summary>
    public string Title => Kind switch
    {
        "dotnet" => ".NET SDK",
        "node" => "Node.js",
        "python" => "Python",
        "git" => "Git",
        "nuget-packages" => "NuGet packages",
        "npm-cache" => "npm cache",
        "cargo" => "Rust (Cargo)",
        "go" => "Go",
        "" => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : Path,
        _ => char.ToUpperInvariant(Kind[0]) + Kind[1..],
    };

    /// <summary>What the row's button says: Allow, or Remove once allowed; nothing when the Host would refuse it.</summary>
    public string Action => Granted ? "Remove" : Refusal is null ? "Allow" : string.Empty;

    /// <summary>Whether the button is shown.</summary>
    public bool HasAction => Action.Length > 0;

    /// <summary>The line under its name: its folder, or why it cannot be allowed.</summary>
    public string Detail => Refusal is { } refused ? refused : Path;

    /// <summary>The automation id of its button.</summary>
    public string ActionId => "toolchains." + (Granted ? "remove." : "allow.") + Key;

    /// <summary>What a screen reader says for its button.</summary>
    public string ActionName => Action + " " + Title + ", " + Path + (Granted ? "" : "; the background service asks you to confirm");

    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName => Title + ", " + (Granted ? "allowed" : Refusal is null ? "not allowed" : "cannot be allowed: " + Refusal) + ", " + Path;

    private string Key => Kind.Length > 0 ? Kind : "folder-" + new string([.. System.IO.Path.GetFileName(Path.TrimEnd('\\', '/')).Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant)]);

    /// <summary>The rows of what the Host detected and what it holds, those it holds and did not detect at the end.</summary>
    public static IReadOnlyList<ToolchainRow> Of(ToolchainDetectBody detected, ToolchainListBody listed, bool canChange)
    {
        ArgumentNullException.ThrowIfNull(detected);
        ArgumentNullException.ThrowIfNull(listed);
        List<ToolchainRow> rows = [.. detected.Candidates.Select(candidate => new ToolchainRow(candidate.Kind, candidate.Path, candidate.Granted, candidate.Granted ? null : candidate.Refusal, canChange))];
        rows.AddRange(listed.Toolchains
            .Where(grant => !rows.Exists(row => string.Equals(row.Path, grant.Path, StringComparison.OrdinalIgnoreCase)))
            .Select(grant => new ToolchainRow(string.Empty, grant.Path, Granted: true, Refusal: null, canChange)));
        return rows;
    }
}
