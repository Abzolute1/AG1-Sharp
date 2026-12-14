namespace Ag1.Host.Mcp.Catalog;

/// <summary>What a <see cref="CatalogRow"/>'s server is, for the directory's filters and order.</summary>
[Flags]
internal enum CatalogRowFlags : byte
{
    /// <summary>None of these.</summary>
    None = 0,

    /// <summary>It can run on this PC.</summary>
    Local = 1,

    /// <summary>It can be reached at an address.</summary>
    Remote = 2,

    /// <summary>Every way to connect needs a key.</summary>
    CredentialsRequired = 4,

    /// <summary>Its publisher marked it deprecated.</summary>
    Deprecated = 8,

    /// <summary>Its publisher lists more than a hundred servers.</summary>
    Bulk = 16,
}
