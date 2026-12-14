namespace Ag1.Security.Windows.Profiles;

/// <summary>One reading of <see cref="AppContainerTable"/>.</summary>
/// <param name="Entries">How many AppContainers have an entry in this sign-in, every program's together.</param>
/// <param name="Own">How many of them are this product's own containers.</param>
public sealed record SandboxTableReading(int Entries, int Own);
