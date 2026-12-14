namespace Ag1.Contracts.Ipc;

/// <summary>
/// <c>toolchain.grant</c> and <c>toolchain.revoke</c> (audit 2026-12-02, C4): the directory to grant or revoke. Owner only;
/// the Host asks the owner who sends it, showing exactly which directories become readable and executable by every container.
/// </summary>
/// <param name="Path">The directory's full path.</param>
public sealed record ToolchainPathBody(string Path);

/// <summary>The answer of <c>toolchain.list</c>, <c>toolchain.grant</c> and <c>toolchain.revoke</c>: the active toolchain grants.</summary>
/// <param name="Toolchains">Each active grant, in path order, as contained processes see it.</param>
public sealed record ToolchainListBody(IReadOnlyList<ToolchainBody> Toolchains);

/// <summary>One active toolchain grant.</summary>
/// <param name="Path">Its final path.</param>
/// <param name="Role">What it is to contained processes, one of <see cref="ToolchainRoles"/>.</param>
/// <param name="SearchDirectories">The directories it puts on the contained search path, in order; none for a package cache.</param>
/// <param name="EntryAdded">Whether the grant added an access entry to it; false for a directory every container could already read.</param>
public sealed record ToolchainBody(string Path, string Role, IReadOnlyList<string> SearchDirectories, bool EntryAdded);

/// <summary>The answer of <c>toolchain.detect</c>: the standard installs the Host found on this machine, granted or not.</summary>
/// <param name="Candidates">Each install found, in a fixed order by kind.</param>
public sealed record ToolchainDetectBody(IReadOnlyList<ToolchainCandidateBody> Candidates);

/// <summary>One install <c>toolchain.detect</c> found.</summary>
/// <param name="Kind">What it is, for example <c>dotnet</c>, <c>node</c>, <c>python</c>, <c>git</c> or <c>nuget-packages</c>.</param>
/// <param name="Path">The directory to grant.</param>
/// <param name="Role">What it would be to contained processes, one of <see cref="ToolchainRoles"/>.</param>
/// <param name="Granted">Whether it is granted now.</param>
/// <param name="Refusal">Why it cannot be granted as it is, when it cannot; null when it can, or when it is granted.</param>
public sealed record ToolchainCandidateBody(string Kind, string Path, string Role, bool Granted, string? Refusal = null);

/// <summary>The words of a toolchain's role on the wire.</summary>
public static class ToolchainRoles
{
    /// <summary>Programs, put on the contained search path.</summary>
    public const string Programs = "programs";

    /// <summary>The NuGet global packages folder, read as a fallback folder.</summary>
    public const string NuGetPackages = "nugetPackages";

    /// <summary>The npm cache.</summary>
    public const string NpmCache = "npmCache";

    /// <summary>Cargo's registry.</summary>
    public const string CargoRegistry = "cargoRegistry";

    /// <summary>pip's cache.</summary>
    public const string PipCache = "pipCache";

    /// <summary>Go's module cache.</summary>
    public const string GoModules = "goModules";

    /// <summary>rustup's home, whose tool chains the proxies in <c>.cargo\bin</c> run.</summary>
    public const string RustupHome = "rustupHome";
}
