using System.Text.Json;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;

namespace Ag1.Providers.Gemini;

/// <summary>
/// The <c>contents</c> of a Gemini request for the neutral messages (native adapters of 2026-12-03): the user's words, the answers
/// and the tool results in order, consecutive messages of one role joined in one content, so that the results of parallel calls go
/// back together. Of the harness's states only the live one, the request's last message, is sent, as user text; the states an
/// earlier request showed are recorded but left out, exactly as on the OpenAI-compatible wire.
/// </summary>
internal static class GeminiContents
{
    /// <summary>The contents, oldest first; an answer with nothing Gemini can be sent back is left out.</summary>
    /// <exception cref="Ag1Exception"><see cref="ErrorCodes.ProviderRequestInvalid"/>: a tool result answers no call of an earlier answer.</exception>
    public static List<Turn> Of(IReadOnlyList<ModelMessage> messages)
    {
        var turns = new List<Turn>();
        for (int index = 0; index < messages.Count; index++)
        {
            (string role, List<GeminiPart> parts) = messages[index] switch
            {
                UserMessage user => ("user", GeminiPart.User(user)),
                TailMessage state when index == messages.Count - 1 => ("user", [GeminiPart.Text(state.Text, signature: null)]),
                TailMessage => ("user", []),
                ToolResultMessage result => ("user", [GeminiPart.Result(result, NameOf(messages, index, result.ToolCallId))]),
                AssistantMessage answer => ("model", Answer(answer)),
                _ => throw new ArgumentException("A message of an unknown kind.", nameof(messages)),
            };

            if (parts.Count == 0)
            {
                continue;
            }

            if (turns.Count > 0 && string.Equals(turns[^1].Role, role, StringComparison.Ordinal))
            {
                turns[^1].Parts.AddRange(parts);
            }
            else
            {
                turns.Add(new Turn(role, parts));
            }
        }

        return turns;
    }

    /// <summary>
    /// The signature of an opaque block that is exactly <c>{"thoughtSignature":"..."}</c>, a Gemini thought signature as
    /// <see cref="GeminiEvents"/> keeps it; null for any other block, another wire's among them.
    /// </summary>
    public static string? SignatureOf(string json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            string? signature = null;
            int members = 0;
            foreach (JsonProperty member in root.EnumerateObject())
            {
                members++;
                if (string.Equals(member.Name, ProviderJson.GeminiSignature, StringComparison.Ordinal) && member.Value.ValueKind == JsonValueKind.String)
                {
                    signature = member.Value.GetString();
                }
            }

            return members == 1 && signature is { Length: > 0 } ? signature : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The parts of an answer that can be sent back: its text and its calls in order, each signature on the part it arrived on, which
    /// is the text or call right after it, or, when another signature or the end of the answer comes first, on an empty text part of
    /// its own. Reasoning text is never sent, and neither is another wire's opaque block.
    /// </summary>
    private static List<GeminiPart> Answer(AssistantMessage answer)
    {
        var parts = new List<GeminiPart>();
        string? pending = null;
        foreach (AssistantBlock block in answer.Blocks)
        {
            switch (block)
            {
                case TextBlock text when text.Text.Length > 0 || pending is not null:
                    parts.Add(GeminiPart.Text(text.Text, pending));
                    pending = null;
                    break;
                case ToolCallBlock call:
                    parts.Add(GeminiPart.Call(call, pending));
                    pending = null;
                    break;
                case OpaqueBlock opaque when SignatureOf(opaque.Json) is { } signature:
                    if (pending is not null)
                    {
                        parts.Add(GeminiPart.Text(string.Empty, pending));
                    }

                    pending = signature;
                    break;
                default:
                    break;
            }
        }

        if (pending is not null)
        {
            parts.Add(GeminiPart.Text(string.Empty, pending));
        }

        return parts;
    }

    /// <summary>The name of the call <paramref name="id"/> names, from the nearest answer before the result.</summary>
    private static string NameOf(IReadOnlyList<ModelMessage> messages, int result, string id)
    {
        for (int index = result - 1; index >= 0; index--)
        {
            if (messages[index] is AssistantMessage answer
                && answer.Blocks.OfType<ToolCallBlock>().FirstOrDefault(call => string.Equals(call.Id, id, StringComparison.Ordinal)) is { } call)
            {
                return call.Name;
            }
        }

        throw new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "A Gemini request may not hold a tool result that answers no earlier call: Gemini names a result by its call's function.");
    }

    /// <summary>One content: its role, <c>user</c> or <c>model</c>, and its parts.</summary>
    internal sealed record Turn(string Role, List<GeminiPart> Parts);
}
