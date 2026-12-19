using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>What the Host's <c>conversation.read</c> and events say, as the items the desktop shows (C13, C17, C21).</summary>
internal static class ConversationItems
{
    /// <summary>A turn as the desktop shows it.</summary>
    internal static TurnItem ItemOf(ConversationTurnBody turn)
    {
        string turnId = TypedId.Format(turn.TurnId);
        return new TurnItem(
            turnId,
            turn.Seq,
            turn.Prompt,
            turn.PromptTruncated,
            [.. turn.Answers.Select(answer => new AnswerItem(
                turnId,
                answer.Request,
                answer.Text,
                answer.TextTruncated,
                answer.Thinking,
                answer.ThinkingTruncated,
                answer.Tools,
                answer.OutputTokens,
                answer.ElapsedMs,
                answer.Calls is null ? null : [.. answer.Calls.Select(call => new ToolCallItem(turnId, call.Id, call.Name, call.Summary, call.Arguments, call.Outcome, call.Detail, SourcesOf(call.Sources), call.Level) { Images = call.Images })],
                answer.Timing is { } timing ? new ServerTiming(timing.PromptTokens, timing.PromptMicros, timing.Generated, timing.GeneratedMicros) : null,
                answer.Images) { Steering = answer.Steering })],
            turn.Outcome,
            turn.EndedSeq,
            turn.ElapsedMs,
            turn.Changes is null ? null : [.. turn.Changes.Select(static change => new ChangeRow(change.Path, change.Kind, change.Changes, change.Added, change.Removed))],
            turn.MoreChanges ?? 0,
            turn.Commands ?? 0)
        {
            StartedUtc = turn.StartedUtc,
            UploadedImage = turn.UploadedImage,
            GoalTurn = turn.GoalTurn,
            UnderGoal = turn.UnderGoal == true,
            Offer = turn.Offer,
            Skills = turn.Skills ?? [],
        };
    }

    /// <summary>The web pages the Host sent, as the desktop shows them (C21); null when it sent none.</summary>
    internal static IReadOnlyList<SourceItem>? SourcesOf(IReadOnlyList<Ag1.Contracts.Tools.WebPageSource>? sources) =>
        sources is null or { Count: 0 } ? null : [.. sources.Select(static source => SourceItem.From(source.Address, source.Title, source.Host, source.Icon))];
}
