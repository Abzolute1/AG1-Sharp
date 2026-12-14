using Ag1.Kernel.Skills;

namespace Ag1.Host.Skills;

/// <summary>A skill as the owner enabled it (skills of 2026-12-10): where it lives, and its folder's digest and files then.</summary>
/// <param name="Source">Where it lives: <c>ag1</c> for AG1's own store.</param>
/// <param name="Folder">Its folder.</param>
/// <param name="Digest">Its folder's digest when it was enabled.</param>
/// <param name="Files">Its files then, each with its digest, so a change can be shown file by file.</param>
internal sealed record EnabledSkill(string Source, string Folder, string Digest, IReadOnlyList<SkillFile> Files);
