namespace Ag1.Kernel.Skills;

/// <summary>One file of a skill's folder (skills of 2026-12-10).</summary>
/// <param name="Path">Its path below the folder, with forward slashes, such as <c>scripts/fill.py</c>.</param>
/// <param name="Sha256">The SHA-256 of its bytes, as <c>sha256:</c> and 64 lower-case hex digits.</param>
/// <param name="Bytes">Its size.</param>
public sealed record SkillFile(string Path, string Sha256, long Bytes);
