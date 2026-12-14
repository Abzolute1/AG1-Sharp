namespace Ag1.Testing.Json;

/// <summary>
/// A JSON value as a tree, independent of any parser. Tests generate these, render them in many equivalent
/// spellings, and check that canonicalisation maps every spelling to the same bytes.
/// </summary>
public abstract record JsonModel
{
    private protected JsonModel()
    {
    }
}
