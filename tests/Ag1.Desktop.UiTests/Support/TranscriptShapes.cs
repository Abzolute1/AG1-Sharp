using System.Globalization;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// The transcripts the scroll tests read (the scroll fix of 2026-12-04), as a scripted Host serves them: the owner's session (one prompt
/// far taller than the window, then many one-line rows and short answers), a long mixed session of more than 300 blocks, and a session
/// of a few blocks each taller than the window. With <c>running</c>, the last turn is still open, so its status line ticks at the foot.
/// </summary>
internal static class TranscriptShapes
{
    private static readonly UuidV7IdSource Ids = new(TimeProvider.System);

    /// <summary>The shapes' names.</summary>
    public static readonly string[] Names = ["owner", "mixed", "tall"];

    /// <summary>The turns of <paramref name="shape"/>; the last is open when <paramref name="running"/>.</summary>
    public static IReadOnlyList<ConversationTurnBody> Turns(string shape, bool running) => shape switch
    {
        "owner" => [Turn(0, Words(4_000), [.. Enumerable.Range(1, 60).Select(static at => Row(at, 1))], open: false), Turn(1, "Now run the tests and fix what fails.", [.. Enumerable.Range(1, 24).Select(static at => Row(at, 1))], running)],
        "mixed" => [.. Enumerable.Range(0, 14).Select(turn => Turn(turn, Words(8 + (turn * 37 % 120)), [.. Enumerable.Range(1, 9).Select(at => Mixed(turn, at))], running && turn == 13))],
        _ => [.. Enumerable.Range(0, 3).Select(turn => Turn(turn, Words(30), [Long(1, 1_400), Long(2, 900), Long(3, 1_800)], running && turn == 2))],
    };

    /// <summary>The open turn of a running shape.</summary>
    public static TurnId OpenTurn(IReadOnlyList<ConversationTurnBody> turns) => turns[^1].TurnId;

    private static ConversationTurnBody Turn(int index, string prompt, IReadOnlyList<ConversationAnswerBody> answers, bool open) => new(
        TurnId.New(Ids),
        100 + (index * 1_000),
        prompt,
        PromptTruncated: false,
        open ? [.. answers, BoardScene.Answer(answers.Count + 1, "Running the tests now.", ("run", "shell", "dotnet test", """{"command":"dotnet test"}""", "running"))] : answers,
        Outcome: open ? null : Ag1.Contracts.Events.TurnOutcome.EndTurn,
        EndedSeq: open ? null : 999 + (index * 1_000),
        ElapsedMs: open ? null : 545_000);

    /// <summary>A thought of one line, a step or two of work, and a short answer.</summary>
    private static ConversationAnswerBody Row(int at, int calls) => With(
        BoardScene.Answer(
            at,
            at % 3 == 0 ? string.Create(CultureInfo.InvariantCulture, $"Step {at} is done: the file reads as expected and nothing else changed.") : string.Empty,
            [.. Enumerable.Range(1, calls + (at % 2)).Select(call => (string.Create(CultureInfo.InvariantCulture, $"r{at}-{call}"), "read", string.Create(CultureInfo.InvariantCulture, $"src/part{at:00}/file{call}.cs"), string.Create(CultureInfo.InvariantCulture, $$"""{"path":"src/part{{at:00}}/file{{call}}.cs"}"""), "done"))]),
        "Checking the next part before changing it.");

    /// <summary>A block of a long mixed session: paragraphs, code, a table, a list, work and thoughts of every length.</summary>
    private static ConversationAnswerBody Mixed(int turn, int at)
    {
        int kind = ((turn * 7) + at) % 6;
        string text = kind switch
        {
            0 => Words(20 + ((turn + at) * 13 % 400)),
            1 => "Here is the change:\n\n```csharp\n" + string.Join('\n', Enumerable.Range(1, 4 + ((turn + at) * 5 % 40)).Select(static line => string.Create(CultureInfo.InvariantCulture, $"    int value{line} = Compute({line}) + {line * 3};"))) + "\n```\n\nThat is all of it.",
            2 => "| Name | Count | Note |\n|---|---|---|\n" + string.Join('\n', Enumerable.Range(1, 3 + (at % 9)).Select(static row => string.Create(CultureInfo.InvariantCulture, $"| item {row} | {row * 7} | fine |"))),
            3 => string.Join('\n', Enumerable.Range(1, 2 + (at % 12)).Select(static item => string.Create(CultureInfo.InvariantCulture, $"- point {item}: {Words(6 + (item % 20))}"))),
            4 => string.Empty,
            _ => "Done.",
        };
        ConversationAnswerBody answer = BoardScene.Answer(
            at,
            text,
            [.. Enumerable.Range(1, at % 4).Select(call => (string.Create(CultureInfo.InvariantCulture, $"m{turn}-{at}-{call}"), call % 2 == 0 ? "grep" : "read", string.Create(CultureInfo.InvariantCulture, $"src/m{turn}/{at}-{call}.cs"), string.Create(CultureInfo.InvariantCulture, $$"""{"path":"src/m{{turn}}/{{at}}-{{call}}.cs"}"""), "done"))]);
        return at % 2 == 0 ? With(answer, Words(10 + (at * 30))) : answer;
    }

    /// <summary>An answer far taller than the window.</summary>
    private static ConversationAnswerBody Long(int at, int words) => BoardScene.Answer(at, Words(words) + "\n\n" + Words(words / 2) + "\n\n" + Words(words / 3));

    private static ConversationAnswerBody With(ConversationAnswerBody answer, string thinking) => answer with { Thinking = thinking };

    /// <summary>Plain prose of <paramref name="count"/> words.</summary>
    public static string Words(int count)
    {
        string[] words = ["the", "notes", "are", "read", "in", "order", "and", "each", "change", "is", "checked", "against", "the", "tests", "before", "it", "lands", "so", "nothing", "breaks"];
        var text = new StringBuilder();
        for (int index = 0; index < count; index++)
        {
            text.Append(words[index % words.Length]).Append(index % 17 == 16 ? ". " : " ");
        }

        return text.ToString().TrimEnd();
    }
}
