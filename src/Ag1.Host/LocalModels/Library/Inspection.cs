using Ag1.Host.LocalModels.Gguf;

namespace Ag1.Host.LocalModels.Library;

/// <summary>What one reading of a model file found.</summary>
/// <param name="Id">Its identity; null when it could not be read.</param>
/// <param name="Parts">Its parts, first part first.</param>
/// <param name="Bytes">Its size, every part counted.</param>
/// <param name="Facts">What its header says; null when it could not be read.</param>
/// <param name="Problem">Why it could not be read, starting in lower case; null when it was.</param>
internal sealed record Inspection(string? Id, IReadOnlyList<string> Parts, long Bytes, GgufFacts? Facts, string? Problem);
