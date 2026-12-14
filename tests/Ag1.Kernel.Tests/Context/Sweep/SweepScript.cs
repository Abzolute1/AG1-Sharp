using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Ag1.Contracts.Model;
using Ag1.Kernel.Tests.Context.Properties;

namespace Ag1.Kernel.Tests.Context.Sweep;

/// <summary>
/// The scripted model of the sweep: it works with one or two tool calls per answer, each result carrying a fact; at the start of a prompt
/// it needs an earlier fact one time in two, and when the request does not show that result whole it reads it back: by its artifact when
/// the request names it, by a search when it does not.
/// </summary>
internal sealed partial class SweepScript(SessionDice dice)
{
    private readonly List<(string CallId, string Fact, string Content)> _facts = [];
    private int _fact;

    /// <summary>How many times the model had to read back what it needed.</summary>
    public int Fetches { get; private set; }

    /// <summary>The answer to <paramref name="request"/>: <paramref name="needs"/> an earlier fact or not, the turn's <paramref name="last"/> or not.</summary>
    public (List<AssistantBlock> Blocks, Dictionary<string, (string Content, bool Error)> Results) Answer(ModelRequest request, bool needs, bool last)
    {
        var blocks = new List<AssistantBlock> { new TextBlock(dice.Text(dice.Next(40, 400))) };
        var results = new Dictionary<string, (string Content, bool Error)>(StringComparer.Ordinal);
        if (needs && _facts.Count > 0 && dice.Chance(2))
        {
            (string callId, string needed, string content) = _facts[Math.Max(0, _facts.Count - 1 - dice.Next(0, 15))];
            if (!Shown(request, callId, content))
            {
                Fetches++;
                string id = "fetch_" + Fetches.ToString(CultureInfo.InvariantCulture);
                string? artifact = ArtifactOf(request, callId);
                blocks.Add(Call(id, "artifact", artifact is null ? $$"""{"op":"search","query":"{{needed}}"}""" : $$"""{"op":"read","id":"{{artifact}}","lines":"1-60"}"""));
                results[id] = ("found " + needed + "\n" + dice.Text(dice.Next(200, 1_500)), false);
            }
        }

        for (int call = last ? 0 : dice.Next(1, 3); call > 0; call--)
        {
            string id = "c" + (++_fact).ToString(CultureInfo.InvariantCulture);
            string tool = new[] { "read", "shell", "grep", "read" }[dice.Next(0, 4)];
            string fact = "fact-" + _fact.ToString(CultureInfo.InvariantCulture);
            string content = Result(fact);
            blocks.Add(Call(id, tool, string.Equals(tool, "shell", StringComparison.Ordinal) ? """{"command":"dotnet build"}""" : string.Create(CultureInfo.InvariantCulture, $$"""{"path":"src/f{{_fact}}.cs"}""")));
            results[id] = (content, false);
            _facts.Add((id, fact, content));
        }

        return (blocks, results);
    }

    /// <summary>A result: mostly small, now and then a medium one, and one in ten a large log or file; its fact stands in its middle.</summary>
    private string Result(string fact)
    {
        int lines = dice.Next(0, 10) switch
        {
            < 7 => dice.Next(5, 50),
            < 9 => dice.Next(50, 160),
            _ => dice.Next(250, 900),
        };
        var text = new StringBuilder();
        for (int line = 1; line <= lines; line++)
        {
            text.Append(line == (lines / 2) + 1 ? fact + " is the value the model will need again" : "an ordinary line of output, about this long, line " + line.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        return text.ToString();
    }

    private static bool Shown(ModelRequest request, string callId, string content) =>
        request.Messages.OfType<ToolResultMessage>().Any(result => string.Equals(result.ToolCallId, callId, StringComparison.Ordinal) && result.Content.Contains(content, StringComparison.Ordinal));

    private static string? ArtifactOf(ModelRequest request, string callId) =>
        request.Messages.OfType<ToolResultMessage>().FirstOrDefault(result => string.Equals(result.ToolCallId, callId, StringComparison.Ordinal)) is { } shown
            && StubArtifact().Match(shown.Content) is { Success: true } match
                ? match.Groups["id"].Value
                : null;

    private static ToolCallBlock Call(string id, string tool, string arguments)
    {
        using JsonDocument parsed = JsonDocument.Parse(arguments);
        return new ToolCallBlock(id, tool, parsed.RootElement.Clone());
    }

    [GeneratedRegex("artifact: (?<id>art_[0-9a-f]{32})", RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, 1_000)]
    private static partial Regex StubArtifact();
}
