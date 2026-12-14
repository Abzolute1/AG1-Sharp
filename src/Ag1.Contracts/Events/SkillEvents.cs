using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Events;

// Journal schema 16 (skills of 2026-12-10): what a session was given of the skills the owner installed, on the session's stream. A
// skill's text is never in an event: the owner's prompt holds what the owner invoked, and a read's receipt holds what the model read.

/// <summary>The three strengths with which a skill comes to be in a session's context.</summary>
public static class SkillTriggers
{
    /// <summary>The owner invoked it with <c>/name</c>: the harness placed it with the owner's message.</summary>
    public const string Owner = "owner";

    /// <summary>The harness said it applies, and the model read it.</summary>
    public const string Harness = "harness";

    /// <summary>The model read it of its own accord.</summary>
    public const string Model = "model";

    /// <summary>Whether <paramref name="trigger"/> is one of the three.</summary>
    public static bool IsKnown(string? trigger) => trigger is Owner or Harness or Model;
}

/// <summary>
/// <c>skill.loaded</c>: the session was given <paramref name="File"/> of the skill <paramref name="Name"/>, or its instructions when
/// no file is named, as its folder was when the owner enabled it.
/// </summary>
/// <param name="Name">The skill's name.</param>
/// <param name="Trigger">One of <see cref="SkillTriggers"/>.</param>
/// <param name="Digest">The digest of the skill's folder it was given from.</param>
/// <param name="Bytes">The UTF-8 bytes of the skill's text the session was given.</param>
/// <param name="OperationId">The read that gave it, for <c>harness</c> and <c>model</c>; null for <c>owner</c>, whose prompt holds it.</param>
/// <param name="File">The skill's file below its folder that was read; null for its instructions.</param>
public sealed record SkillLoaded(string Name, string Trigger, Sha256Digest Digest, long Bytes, OperationId? OperationId = null, string? File = null) : EventPayload;

/// <summary>
/// <c>skill.suggested</c>: at the start of a turn the owner's request was for these skills, by the matcher, so the tail says they apply
/// until the turn ends or the model reads one; at most two, best first. A turn the harness starts is never matched.
/// </summary>
/// <param name="Names">The skills, best first.</param>
public sealed record SkillSuggested(IReadOnlyList<string> Names) : EventPayload
{
    /// <inheritdoc />
    public bool Equals(SkillSuggested? other) => other is not null && Same.Items(Names, other.Names);

    /// <inheritdoc />
    public override int GetHashCode() => Names.Count;
}
