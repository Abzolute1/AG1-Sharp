namespace Ag1.Host.LocalModels.Backends;

/// <summary>
/// The form of <c>ag1s-backend.json</c>, which the Host writes into a backend folder it unpacked: what the folder holds, so its
/// version and build are read from the folder itself, as they are for any other.
/// </summary>
/// <param name="Version">The format's version: 1.</param>
/// <param name="Tag">The llama.cpp release, such as <c>b12606</c>.</param>
/// <param name="Flavour">What it runs on, such as <c>CUDA 12</c>.</param>
/// <param name="Assets">The release files it was unpacked from.</param>
internal sealed record BackendMarker(int Version, string Tag, string Flavour, IReadOnlyList<string> Assets);
