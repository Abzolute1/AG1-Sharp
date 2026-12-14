namespace Ag1.Cli.Json;

/// <summary>The <c>--json</c> document of <c>ag1s memory list</c> (owner memory of 2026-12-12), under the rules of <see cref="CliJson"/>.</summary>
internal static class MemoryJson
{
    /// <summary>One list of entries.</summary>
    /// <param name="Version">The document's version of member names, <see cref="CliJson.Version"/>.</param>
    /// <param name="Scope"><c>user</c> for the entries about you, <c>workspace</c> for a folder's.</param>
    /// <param name="Active">How many entries are active, each given to the model with every message.</param>
    /// <param name="MostActive">The most active entries the list may hold.</param>
    /// <param name="Entries">The entries, active first.</param>
    /// <param name="WorkspaceId">The folder's workspace, for a folder's list.</param>
    /// <param name="Folder">The folder, for a folder's list.</param>
    /// <param name="Off">True while the owner has turned this kind of memory off, so that no entry of it is given to a model; absent while on.</param>
    internal sealed record List(int Version, string Scope, int Active, int MostActive, IReadOnlyList<Entry> Entries, string? WorkspaceId = null, string? Folder = null, bool? Off = null);

    /// <summary>One entry.</summary>
    /// <param name="Id">The entry, <c>mem_...</c>.</param>
    /// <param name="Text">What it says.</param>
    /// <param name="State"><c>active</c> or <c>archived</c>.</param>
    /// <param name="Priority"><c>core</c> or <c>normal</c>.</param>
    /// <param name="Kind">decision, style, breakage or fact.</param>
    /// <param name="UpdatedUtc">When it last changed.</param>
    /// <param name="By"><c>owner</c> or <c>model</c>, when the list says who wrote it.</param>
    internal sealed record Entry(string Id, string Text, string State, string Priority, string Kind, string UpdatedUtc, string? By = null);
}
