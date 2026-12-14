namespace Ag1.Kernel.Skills;

/// <summary>A skill the Host serves, as a turn's list knows it (skills of 2026-12-10).</summary>
/// <param name="Name">Its name.</param>
/// <param name="Listing">What it does and when to use it, as one line.</param>
/// <param name="Digest">The digest of its folder.</param>
/// <param name="ModelInvocable">Whether the model is shown it and may read it.</param>
/// <param name="UserInvocable">Whether the owner may invoke it with <c>/name</c>.</param>
public sealed record SkillListing(string Name, string Listing, string Digest, bool ModelInvocable = true, bool UserInvocable = true);
