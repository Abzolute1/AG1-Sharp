using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// The skills a turn reads (skills of 2026-12-10), under the message that began it: one quiet line beside an open book, "Using skill
/// code-to-video", whether the owner invoked it with <c>/name</c> or the model read it. The names are the Host's, from the turn's
/// <c>skill.loaded</c> events; the line does nothing when chosen.
/// </summary>
public sealed partial class SkillBlock : TranscriptBlock
{
    internal SkillBlock(string turnId)
        : base(turnId, "skills")
    {
    }

    /// <summary>The line: "Using skill code-to-video", or "Using skills a, b" for more than one.</summary>
    [ObservableProperty]
    public partial string Line { get; private set; } = string.Empty;

    /// <summary>The automation id of the line.</summary>
    public string AutomationId => $"conversation.skills.{TurnId}";

    /// <summary>The words of the line for <paramref name="names"/>.</summary>
    public static string LineOf(IReadOnlyList<string> names) =>
        (names.Count == 1 ? "Using skill " : "Using skills ") + string.Join(", ", names);

    internal void Show(IReadOnlyList<string> names) => Line = LineOf(names);
}
