namespace Ag1.Domain.Containment;

/// <summary>
/// What a granted toolchain directory is to contained processes (audit 2026-12-02, T1 and T2). A package cache is read in
/// place and never written: the child's environment names it where its ecosystem reads one, and its own writes go to scratch.
/// </summary>
public enum ToolchainRole
{
    /// <summary>Programs: the directory and its <c>bin</c>, <c>cmd</c> and <c>Scripts</c> go on the search path.</summary>
    Programs = 0,

    /// <summary>The NuGet global packages folder, read as a fallback folder.</summary>
    NuGetPackages = 1,

    /// <summary>The npm cache.</summary>
    NpmCache = 2,

    /// <summary>Cargo's registry (<c>.cargo\registry</c>).</summary>
    CargoRegistry = 3,

    /// <summary>pip's cache.</summary>
    PipCache = 4,

    /// <summary>Go's module cache.</summary>
    GoModules = 5,

    /// <summary>rustup's home (<c>.rustup</c>), whose tool chains the proxies in <c>.cargo\bin</c> run.</summary>
    RustupHome = 6,
}
