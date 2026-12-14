namespace Ag1.Host.Mcp.Catalog;

/// <summary>The kinds of package AG1 Sharp installs.</summary>
internal enum PackageKind
{
    /// <summary>One it does not install.</summary>
    None = 0,

    /// <summary>An npm package, run by Node.js.</summary>
    Npm = 1,

    /// <summary>A Python package from PyPI, installed and run by uv.</summary>
    Python = 2,

    /// <summary>A container image, fetched and run by Docker.</summary>
    Docker = 3,
}
