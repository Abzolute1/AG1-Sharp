using System.Text;
using System.Text.Json;
using Ag1.LiveSmoke;
using Ag1.Testing.Providers;

namespace Ag1.Host.Tests.LiveSmoke;

/// <summary>
/// The extended run's offline model behind the loopback fixture server: it reads each request as the API would get it, finds the
/// turn's prompt (the last user text that is not the harness's state) and how many answers the turn has had, and asks its rules
/// what to answer. Its usage is made up the same way every time: a prompt of one token per 3.4 bytes of body, read from the cache
/// as far as the conversation's previous request went.
/// </summary>
internal sealed class ScriptedModel
{
    private readonly Lock _gate = new();
    private readonly Func<ScriptedTurn, ScriptedReply?> _rules;
    private readonly Dictionary<string, long> _prompts = new(StringComparer.Ordinal);
    private readonly List<string> _unscripted = [];
    private int _number;

    /// <summary>A model answering by <paramref name="rules"/>; a request no rule answers gets a plain text answer and is remembered.</summary>
    public ScriptedModel(Func<ScriptedTurn, ScriptedReply?> rules) => _rules = rules;

    /// <summary>The prompts no rule answered, with their step.</summary>
    public IReadOnlyList<string> Unscripted
    {
        get
        {
            lock (_gate)
            {
                return [.. _unscripted];
            }
        }
    }

    /// <summary>The fixture server's responder.</summary>
    public FixtureAnswer Respond(FixtureRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ScriptedTurn turn = Read(request.Body);
        ScriptedReply? reply = _rules(turn);
        lock (_gate)
        {
            _number++;
            if (reply is null)
            {
                _unscripted.Add($"{turn.Role} step {turn.Step}: {turn.Prompt}");
            }

            long prompt = request.Body.Length * 10L / 34;
            string key = turn.Role + ":" + turn.First;
            long read = Math.Min(_prompts.GetValueOrDefault(key), prompt - 10);
            _prompts[key] = prompt;
            return ScriptedAnswers.Of(_number, reply ?? ScriptedReply.Say("unscripted"), (10, prompt - 10 - read, read));
        }
    }

    private static ScriptedTurn Read(ReadOnlyMemory<byte> body)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        JsonElement root = document.RootElement;
        string[] tools = root.TryGetProperty("tools", out JsonElement list) ? [.. list.EnumerateArray().Select(static tool => tool.GetProperty("name").GetString() ?? "?")] : [];
        JsonElement[] messages = [.. root.GetProperty("messages").EnumerateArray()];
        int at = -1;
        string prompt = string.Empty;
        for (int index = messages.Length - 1; index >= 0 && at < 0; index--)
        {
            if (!string.Equals(messages[index].GetProperty("role").GetString(), "user", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (string text in Texts(messages[index]))
            {
                if (!text.StartsWith("<harness-state>", StringComparison.Ordinal) && !text.StartsWith("[harness state", StringComparison.Ordinal) && !text.StartsWith("<untrusted", StringComparison.Ordinal))
                {
                    (at, prompt) = (index, text);
                }
            }
        }

        int step = messages.Skip(at + 1).Count(static message => string.Equals(message.GetProperty("role").GetString(), "assistant", StringComparison.Ordinal));
        var all = new StringBuilder();
        Collect(root.GetProperty("messages"), all);
        string first = messages.Length > 0 ? string.Join("|", Texts(messages[0])) : string.Empty;
        return new ScriptedTurn(RequestRoles.Of(tools), prompt, step, all.ToString(), tools, first.Length > 80 ? first[..80] : first);
    }

    private static IEnumerable<string> Texts(JsonElement message)
    {
        JsonElement content = message.GetProperty("content");
        if (content.ValueKind == JsonValueKind.String)
        {
            yield return content.GetString() ?? string.Empty;
            yield break;
        }

        foreach (JsonElement block in content.EnumerateArray())
        {
            if (string.Equals(block.GetProperty("type").GetString(), "text", StringComparison.Ordinal))
            {
                yield return block.GetProperty("text").GetString() ?? string.Empty;
            }
        }
    }

    private static void Collect(JsonElement element, StringBuilder into)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                into.Append(element.GetString()).Append('\n');
                break;
            case JsonValueKind.Object:
                foreach (JsonProperty member in element.EnumerateObject())
                {
                    Collect(member.Value, into);
                }

                break;
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    Collect(item, into);
                }

                break;
            default:
                break;
        }
    }
}
