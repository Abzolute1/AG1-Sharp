namespace Ag1.Host.LocalModels.Sources;

/// <summary>The form of the shipped <c>LlamaReleases.json</c>: the tested release this build pins, its checksums with it.</summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Repository">The official repository, <c>ggml-org/llama.cpp</c>.</param>
/// <param name="Checked">When the pin was checked against GitHub.</param>
/// <param name="Tested">The tested release.</param>
internal sealed record LlamaReleasesFile(int Version, string Repository, string Checked, LlamaRelease Tested);
