namespace Ag1.Contracts.Ipc;

/// <summary><c>backend.add</c>: a folder that holds <c>llama-server.exe</c>, used where it lies.</summary>
/// <param name="Path">The folder's full path, or the full path of its <c>llama-server.exe</c>.</param>
/// <param name="Name">Its name; null for one made from its version and build.</param>
/// <param name="Description">A short description; null for none.</param>
public sealed record BackendAddBody(string Path, string? Name = null, string? Description = null);

/// <summary>
/// <c>backend.command.add</c>: a backend started by its own command, such as a launcher that starts Strata and exits once it serves. The
/// desktop runs the program with the owner's rights, outside every sandbox, so the method is the owner's alone.
/// </summary>
/// <param name="Program">The program's full path; it must exist.</param>
/// <param name="Arguments">Its arguments as one Windows command line, passed exactly; null for none.</param>
/// <param name="Name">Its name; null for the program's file name.</param>
/// <param name="Description">A short description; null for none.</param>
public sealed record BackendCommandBody(string Program, string? Arguments = null, string? Name = null, string? Description = null);

/// <summary><c>backend.rename</c>, <c>backend.describe</c> and <c>backend.default.set</c>: a backend and, for the first two, its new text.</summary>
/// <param name="Id">The backend.</param>
/// <param name="Text">Its new name or description; ignored by <c>backend.default.set</c>.</param>
public sealed record BackendChangeBody(string Id, string? Text = null);

/// <summary><c>backend.remove</c>.</summary>
/// <param name="Id">The backend.</param>
/// <param name="Force">Whether to remove it although models are pinned to it; they then use the default.</param>
public sealed record BackendRemoveBody(string Id, bool Force = false);

/// <summary>The answer of every <c>backend.*</c> method.</summary>
/// <param name="Backends">Every backend, newest first.</param>
/// <param name="DefaultId">The default; null when there is none.</param>
/// <param name="Message">What a change did or why it did not happen, in words; null for a list.</param>
public sealed record BackendListBody(IReadOnlyList<BackendBody> Backends, string? DefaultId = null, string? Message = null);

/// <summary>One backend: a llama.cpp folder, or a program started by its own command.</summary>
/// <param name="Id">Its id.</param>
/// <param name="Name">Its name.</param>
/// <param name="Description">Its description; null for none.</param>
/// <param name="Folder">Its folder.</param>
/// <param name="Owned">Whether the product downloaded it into its own folder (removing it deletes that folder); false for one used by reference.</param>
/// <param name="Version">Its llama.cpp build, such as <c>b12606</c>; null when its folder does not say.</param>
/// <param name="Flavour">What it runs on: <c>CUDA 12</c>, <c>CUDA 13</c>, <c>Vulkan</c>, <c>CPU</c> and so on; null when unknown.</param>
/// <param name="Present">Whether its <c>llama-server.exe</c>, or for one with its own command its program, is there.</param>
/// <param name="IsDefault">Whether it is the default.</param>
/// <param name="PinnedModels">The names of the models pinned to it.</param>
/// <param name="AddedUtc">When it was added.</param>
/// <param name="Program">For one started by its own command, its program's full path; null for a llama.cpp folder.</param>
/// <param name="Arguments">For one started by its own command, its arguments exactly; null for none.</param>
public sealed record BackendBody(string Id, string Name, string Folder, bool Owned, bool Present, bool IsDefault, IReadOnlyList<string> PinnedModels, DateTimeOffset AddedUtc, string? Description = null, string? Version = null, string? Flavour = null, string? Program = null, string? Arguments = null)
{
    /// <summary>Whether it is started by its own command: the Host's llama-server arguments are not passed to it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasCommand => Program is not null;
}

/// <summary><c>llamacpp.plan</c> and <c>llamacpp.download</c>.</summary>
/// <param name="Latest">Whether to take GitHub's newest build instead of the tested one this release pins.</param>
/// <param name="Name">For a download, the new backend's name; null for one made from its version and build.</param>
/// <param name="Description">For a download, its description.</param>
public sealed record LlamaRequestBody(bool Latest = false, string? Name = null, string? Description = null);

/// <summary>The answer of <c>llamacpp.plan</c>: what would be downloaded for this PC and why.</summary>
/// <param name="Tag">The build, such as <c>b12606</c>.</param>
/// <param name="Tested">Whether it is the tested build this release pins.</param>
/// <param name="Flavour">What it runs on: <c>CUDA 12</c>, <c>Vulkan</c>, <c>CPU</c>.</param>
/// <param name="Reason">Why that one, in one line.</param>
/// <param name="Files">The files: the build, and for CUDA its runtime.</param>
/// <param name="Bytes">Their size together.</param>
public sealed record LlamaPlanBody(string Tag, bool Tested, string Flavour, string Reason, IReadOnlyList<string> Files, long Bytes);
