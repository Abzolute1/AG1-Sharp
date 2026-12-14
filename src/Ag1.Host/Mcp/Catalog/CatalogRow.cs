using System.Runtime.InteropServices;

namespace Ag1.Host.Mcp.Catalog;

/// <summary>
/// One server in <see cref="CatalogIndex"/>: where its words are in the index's text (its version, then its name, id, publisher and
/// description in lower case, each in UTF-8), what the filters and the order need, and where its record is.
/// </summary>
[StructLayout(LayoutKind.Auto)]
internal struct CatalogRow
{
    /// <summary>Where its words start in the index's text.</summary>
    public int Text;

    /// <summary>The lengths in bytes of its version, and of its lower-case name, id, publisher and description.</summary>
    public ushort Version, LowName, LowId, LowPublisher, LowDescription;

    /// <summary>Its place on the curated list, from 1; 0 when not on it.</summary>
    public int Rank;

    /// <summary>Its stars on the curated list.</summary>
    public int Stars;

    /// <summary>As <see cref="CatalogEntry.Standing"/>.</summary>
    public sbyte Standing;

    /// <summary>Its <see cref="CatalogRowFlags"/>.</summary>
    public CatalogRowFlags Flags;

    /// <summary>When it was first published and last updated, in UTC ticks; 0 when not known.</summary>
    public long Published, Updated;

    /// <summary>Where its record starts in the cache file; below 0, its place among the entries the index holds, as -1 - place.</summary>
    public long Offset;

    /// <summary>Its record's length in bytes in the cache file.</summary>
    public int Length;

    /// <summary>Whether it is on the curated list.</summary>
    public readonly bool Featured => Rank > 0;

    /// <summary>Whether it has <paramref name="flag"/>.</summary>
    public readonly bool Has(CatalogRowFlags flag) => (Flags & flag) != CatalogRowFlags.None;
}
