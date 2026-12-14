namespace Ag1.Contracts.Ipc;

/// <summary><c>host.status</c>'s request; <c>{}</c> asks for the status alone.</summary>
/// <param name="Setup">True to have the answer say what a client needs to choose its first screen (owner connections only).</param>
public sealed record HostStatusRequestBody(bool? Setup = null);

/// <summary>
/// What a client needs to choose its first screen, in one call (first-run data of 2026-12-03): whether a model can be used now,
/// which providers have a key, which model servers were found on this PC, and whether a folder is granted. No key, fingerprint or
/// address is in it.
/// </summary>
/// <param name="ModelReady">Whether the default model of new sessions is chosen and can be used now.</param>
/// <param name="ModelsAvailable">How many models a session could use now.</param>
/// <param name="Keys">The ids of the providers whose key is stored, such as <c>anthropic</c>; empty with none.</param>
/// <param name="LocalServers">The ids of the model servers found answering on this PC; empty with none.</param>
/// <param name="FolderGranted">Whether at least one folder is granted as a workspace.</param>
/// <param name="DefaultModel">The id of the default model of new sessions; absent when none is chosen.</param>
public sealed record HostSetupBody(bool ModelReady, int ModelsAvailable, IReadOnlyList<string> Keys, IReadOnlyList<string> LocalServers, bool FolderGranted, string? DefaultModel = null);
