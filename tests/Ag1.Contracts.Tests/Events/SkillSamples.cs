using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tests.Events;

/// <summary>The skills' events of journal schema 15 (2026-12-10), each with its canonical JSON.</summary>
internal static class SkillSamples
{
    private const string Digest1 = "sha256:6b86b273ff34fce19d6b804eff5a3f5747ada4eaa22f1d49c01e52ddb7875b4b";
    private const string Op = "opn_00000000000000000000000000000001";
    private static readonly Sha256Digest D1 = Sha256Digest.Compute("1"u8);

    /// <summary>The types, in the registry's order.</summary>
    public static IReadOnlyList<string> Types { get; } = [EventTypes.SkillLoaded, EventTypes.SkillSuggested];

    public static IReadOnlyList<(string Type, EventPayload Payload, string Json)> All { get; } =
    [
        (EventTypes.SkillLoaded, new SkillLoaded("release-notes", SkillTriggers.Model, D1, 2_048, new OperationId(1), "references/style.md"),
            "{\"bytes\":2048,\"digest\":\"" + Digest1 + "\",\"file\":\"references/style.md\",\"name\":\"release-notes\",\"operationId\":\"" + Op + "\",\"trigger\":\"model\"}"),
        (EventTypes.SkillSuggested, new SkillSuggested(["release-notes", "changelog-entry"]),
            "{\"names\":[\"release-notes\",\"changelog-entry\"]}"),
    ];
}
