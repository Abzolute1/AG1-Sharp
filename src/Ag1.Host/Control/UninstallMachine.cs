namespace Ag1.Host.Control;

/// <summary>
/// What <c>host.uninstall</c> undoes outside the journal: this installation's AppContainer profiles, those of the names given
/// that are registered, and never another's (plan revision 130, H9); and the vault's credentials.
/// </summary>
internal sealed record UninstallMachine(
    Func<IReadOnlyCollection<string>, IReadOnlyList<string>> Profiles,
    Func<IReadOnlyCollection<string>, IReadOnlyList<string>> DeleteProfiles,
    Func<IReadOnlyList<string>> VaultEntries,
    Func<int> Purge);
