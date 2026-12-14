using System.Text;
using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Context.Compiler;

/// <summary>
/// Conversations for the compiler's tests: written by hand with the small helpers, or generated from a seed
/// (design spec AC-4.23 … AC-4.26: mixed message sizes, tool rounds, leases). The same seed always gives
/// the same conversation.
/// </summary>
internal sealed class Branches
{
    public const string Boundary = "0123456789abcdef0123456789abcdef";
    private const string Digest = "9f86d081884c7d659a2feae0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    private readonly List<BranchItem> _items = [];
    private long _seq;

    /// <summary>The conversation so far.</summary>
    public IReadOnlyList<BranchItem> Items => _items;

    /// <summary>The text of every stored result and payload by artifact id: the backing store the stubs point into.</summary>
    public Dictionary<string, string> Stored { get; } = new(StringComparer.Ordinal);

    public static ContextBudget Budget(int window) => ContextBudget.From(new CompilerOptions(window));

    public static CompileOptions Options(int window, int admitted = 0, bool canonical = false, int fixedTokens = 200) =>
        new(Budget(window), fixedTokens, Boundary, admitted, canonical);

    public static string Text(int bytes, char fill = 'x') => string.Concat(Enumerable.Range(0, (bytes / 50) + 1).Select(line => $"line {line:D5} " + new string(fill, 38) + "\n"))[..bytes];

    public Branches User(string text)
    {
        _items.Add(new UserItem(++_seq, new UserMessage(text)));
        return this;
    }

    public Branches Say(string text, string thinking = "")
    {
        AssistantBlock[] blocks = thinking.Length > 0 ? [new ThinkingBlock(thinking), new TextBlock(text)] : [new TextBlock(text)];
        _items.Add(new AssistantItem(++_seq, new AssistantMessage(blocks)));
        return this;
    }

    /// <summary>An answer of the blocks given.</summary>
    public Branches Answer(params AssistantBlock[] blocks)
    {
        _items.Add(new AssistantItem(++_seq, new AssistantMessage(blocks)));
        return this;
    }

    /// <summary>One round: an answer that calls a tool, and the tool's result, stored as an artifact.</summary>
    public Branches Round(string tool, int resultBytes, bool leased = false, int payloadBytes = 0, bool answered = true)
    {
        long seq = ++_seq;
        string callId = "call" + seq;
        string arguments = payloadBytes > 0
            ? WriteObject(("path", $"src/file{seq}.txt"), ("content", Text(payloadBytes, 'p')))
            : $$"""{"path":"src/file{{seq}}.txt"}""";
        using JsonDocument parsed = JsonDocument.Parse(arguments);
        var payloads = new Dictionary<string, PayloadRef>(StringComparer.Ordinal);
        if (payloadBytes > 0)
        {
            payloads[callId] = new PayloadRef($"src/file{seq}.txt", Keep("art_p" + seq, arguments), arguments.Length, Digest);
        }

        _items.Add(new AssistantItem(seq, new AssistantMessage([new ToolCallBlock(callId, tool, parsed.RootElement.Clone())]), payloads));
        if (answered)
        {
            string content = Text(resultBytes);
            var stored = new StubSource(Keep("art_r" + (seq + 1), content), tool, content, resultBytes, Digest);
            _items.Add(Result(++_seq, callId, tool, content, stored, leased));
        }

        return this;
    }

    /// <summary>A read of the skill <paramref name="name"/> whose instructions have <paramref name="bodyBytes"/> bytes, given in its frame (skills of 2026-12-10).</summary>
    public Branches SkillRead(string name, int bodyBytes)
    {
        long seq = ++_seq;
        string callId = "call" + seq;
        using JsonDocument parsed = JsonDocument.Parse($$"""{"path":"skill:{{name}}"}""");
        _items.Add(new AssistantItem(seq, new AssistantMessage([new ToolCallBlock(callId, "read", parsed.RootElement.Clone())])));
        string content = SkillFrameOf(name, bodyBytes);
        var stored = new StubSource(Keep("art_r" + (seq + 1), content), "read", content, Encoding.UTF8.GetByteCount(content), Digest);
        _items.Add(new ResultItem(++_seq, new ToolResultMessage(callId, content, IsError: false), "read", null, Encoding.UTF8.GetByteCount(content), 24 * 1024, stored));
        return this;
    }

    /// <summary>The frame of a skill named <paramref name="name"/> whose instructions have <paramref name="bodyBytes"/> bytes.</summary>
    public static string SkillFrameOf(string name, int bodyBytes) =>
        $"<skill name=\"{name}\" from=\"ag1\" sha256=\"sha256:{Digest}\">\nSkill instructions.\n\n{Text(bodyBytes, 's')}\n</skill>";

    /// <summary>A tool result as it is written: its text inside the envelope, with the artifact that holds the text.</summary>
    public static ResultItem Result(long seq, string callId, string tool, string content, StubSource? stored, bool leased = false) => new(
        seq,
        new ToolResultMessage(callId, Envelope.Wrap("tool:" + tool, null, content, Boundary), IsError: false),
        tool,
        OperationId: null,
        Encoding.UTF8.GetByteCount(content),
        BudgetBytes: 24 * 1024,
        stored,
        leased);

    /// <summary>A conversation of <paramref name="turns"/> turns generated from <paramref name="seed"/>.</summary>
    public static Branches Generate(int seed, int turns)
    {
        var dice = new Dice(seed);
        var branch = new Branches();
        for (int turn = 0; turn < turns; turn++)
        {
            branch.User($"Turn {turn}: " + Text(dice.Next(20, 400), 'u'));
            int rounds = dice.Next(0, 5);
            for (int round = 0; round < rounds; round++)
            {
                bool writes = dice.Next(0, 4) == 0;
                branch.Round(writes ? "write" : dice.Next(0, 2) == 0 ? "read" : "shell", dice.Next(40, dice.Next(0, 5) == 0 ? 30_000 : 4_000), leased: dice.Next(0, 12) == 0, payloadBytes: writes ? dice.Next(100, 6_000) : 0);
            }

            branch.Say("Answer " + turn + ": " + Text(dice.Next(10, 600), 'a'), dice.Next(0, 3) == 0 ? Text(dice.Next(50, 2_000), 't') : string.Empty);
        }

        return branch;
    }

    private string Keep(string artifactId, string text)
    {
        Stored[artifactId] = text;
        return artifactId;
    }

    /// <summary>Whole numbers from a seed.</summary>
    private sealed class Dice(int seed)
    {
        private readonly SeededRandomSource _source = new((ulong)seed);

        public int Next(int from, int to)
        {
            Span<byte> bytes = stackalloc byte[4];
            _source.Fill(bytes);
            return from + (int)(BitConverter.ToUInt32(bytes) % (uint)(to - from));
        }
    }

    /// <summary>A JSON object of string members, in order, written as the serializer would write it.</summary>
    private static string WriteObject(params (string Name, string Value)[] members)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach ((string name, string value) in members)
            {
                writer.WriteString(name, value);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
