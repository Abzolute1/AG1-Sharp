namespace Ag1.Host.LocalModels.Sources;

/// <summary>One llama.cpp release: its build tag and the files it publishes for Windows.</summary>
/// <param name="Tag">The build, such as <c>b12606</c>.</param>
/// <param name="Published">When it was published, as GitHub gives it.</param>
/// <param name="Assets">Its files.</param>
internal sealed record LlamaRelease(string Tag, string? Published, IReadOnlyList<LlamaAsset> Assets);
