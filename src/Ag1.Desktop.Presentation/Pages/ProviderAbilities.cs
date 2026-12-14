namespace Ag1.Desktop.Presentation.Pages;

/// <summary>What a Host can do with providers (v11, stage D), so the Models section offers only what works and says where it cannot.</summary>
/// <param name="ListsProviders">Whether the Host lists every provider itself (<c>provider.list</c>); else the section lists what it can name.</param>
/// <param name="ChecksKeys">Whether a key is checked with the provider before it is kept (<c>provider.setKey</c>).</param>
/// <param name="AsksToKeep">Whether keeping a key asks the owner once more in the approval sheet (today's <c>secret.set</c>).</param>
/// <param name="Checks">Whether a kept key can be checked again (<c>provider.check</c>).</param>
public sealed record ProviderAbilities(bool ListsProviders, bool ChecksKeys, bool AsksToKeep, bool Checks);
