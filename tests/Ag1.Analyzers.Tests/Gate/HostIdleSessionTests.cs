using System.Text.Json;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// The Host's idle budget's session (§10.6; plan revision 129, design notes H8): fifty turns typed, fifty
/// text replies, and a count of the answers that is never satisfied by fewer.
/// </summary>
public sealed class HostIdleSessionTests
{
    [Fact]
    public void The_transcript_has_a_header_and_one_text_reply_for_each_turn()
    {
        string[] lines = HostIdleSession.Transcript().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(HostIdleSession.Turns + 1, lines.Length);
        Assert.Equal("ag1s-transcript", JsonDocument.Parse(lines[0]).RootElement.GetProperty("format").GetString());
        Assert.All(lines[1..], static line =>
        {
            using JsonDocument reply = JsonDocument.Parse(line);
            JsonElement[] events = [.. reply.RootElement.GetProperty("respond").EnumerateArray()];
            Assert.Equal(["text-delta", "usage", "stop"], events.Select(static e => e.GetProperty("event").GetString()), StringComparer.Ordinal);
            Assert.Equal("EndTurn", events[2].GetProperty("reason").GetString());
        });
    }

    [Fact]
    public void Fifty_prompts_are_typed_and_an_empty_line_ends_the_conversation()
    {
        string[] lines = HostIdleSession.Typed().Split('\n');

        Assert.Equal(HostIdleSession.Turns, lines.Count(static line => line.StartsWith("Question ", StringComparison.Ordinal)));
        Assert.EndsWith("\n\n", HostIdleSession.Typed(), StringComparison.Ordinal);
    }

    [Fact]
    public void Only_every_answer_counts_as_the_whole_session()
    {
        string transcript = HostIdleSession.Transcript();
        string all = string.Join('\n', transcript.Split('\n').Select(static line => line.Contains("text-delta", StringComparison.Ordinal) ? JsonDocument.Parse(line).RootElement.GetProperty("respond")[0].GetProperty("text").GetString() : string.Empty));

        Assert.Equal(HostIdleSession.Turns, HostIdleSession.Answered(all));
        Assert.Equal(HostIdleSession.Turns - 1, HostIdleSession.Answered(all.Replace("Answer 50 of", "Answer of", StringComparison.Ordinal)));
        Assert.Equal(0, HostIdleSession.Answered(string.Empty));
    }
}
