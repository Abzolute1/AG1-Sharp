using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Subagents;

/// <summary>A <c>task</c> call as the catalog let it through (plan revision 52, T1, T6, T10; parallel subagents of 2026-12-03).</summary>
/// <param name="Profile">What the child may do.</param>
/// <param name="Prompt">What it is asked.</param>
/// <param name="Turns">
/// The most model requests of its run: the parent's <c>turns</c>, or for a resumed child what is left of them; null for no cap, which a
/// child the parent gave none has (row D-P8-124: it runs until it answers, its parent's turn or the owner stops it, or an error ends it).
/// </param>
/// <param name="ResumeFrom">The suspended child it continues; null for a new one.</param>
/// <param name="Claims">An implement child's claims, as given; null for none, which is the whole workspace.</param>
/// <param name="WaitFor">With several calls in one answer: how many must succeed before the rest are stopped; null for all.</param>
internal sealed record TaskCall(SubagentProfile Profile, string Prompt, int? Turns, SubagentId? ResumeFrom, IReadOnlyList<string>? Claims = null, int? WaitFor = null)
{
    public static TaskCall Read(JsonElement arguments)
    {
        SubagentProfile profile = arguments.GetProperty("profile").GetString() is "implement" ? SubagentProfile.Implement : SubagentProfile.Explore;
        int? turns = arguments.TryGetProperty("turns", out JsonElement given) ? given.GetInt32() : null;
        SubagentId? resume = arguments.TryGetProperty("resumeFrom", out JsonElement from) && SubagentId.TryParse(from.GetString(), out SubagentId id) ? id : null;
        IReadOnlyList<string>? claims = profile == SubagentProfile.Implement && arguments.TryGetProperty("claims", out JsonElement claimed) && claimed.ValueKind == JsonValueKind.Array
            ? [.. claimed.EnumerateArray().Select(static claim => claim.GetString() ?? string.Empty)]
            : null;
        int? waitFor = arguments.TryGetProperty("waitFor", out JsonElement wait) && wait.TryGetInt32(out int enough) && enough >= 1 ? enough : null;
        return new TaskCall(profile, arguments.GetProperty("prompt").GetString()!, turns, resume, claims, waitFor);
    }

    /// <summary>What an implement child may write: its claims, or the whole workspace when it gave none.</summary>
    public ChildClaims Writes => ChildClaims.Of(Claims);
}
