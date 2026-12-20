using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;

namespace Ag1.Kernel.Turns;

/// <summary>
/// Assembles the events of one response stream into the answer they describe (design spec P3.4 contract 5).
/// A stream that ends without a stop event, or that does not fit together, is an error of the provider.
/// </summary>
internal static class ResponseReader
{
    /// <summary>
    /// Only the increments a broken stream actually reported. Discard partial text and calls
    /// before reading, so malformed content cannot erase usage. Never sent to the conversation.
    /// </summary>
    public static ModelResponse Interrupted(IEnumerable<ModelEvent> events) =>
        Read([.. events.OfType<Usage>(), new Error(ErrorCodes.ProviderStreamIncomplete.Class, ErrorCodes.ProviderStreamIncomplete.Value)]);

    public static ModelResponse Read(IReadOnlyList<ModelEvent> events)
    {
        var blocks = new List<AssistantBlock>();
        var open = new Dictionary<string, (int Index, string Name, StringBuilder Arguments)>(StringComparer.Ordinal);
        var used = new Usage(0, 0);
        StopReason? stop = null;
        bool image = false;
        Error? error = null;
        Domain.Primitives.Sha256Digest? body = null;
        foreach (ModelEvent one in events)
        {
            Require(stop is null, "an event follows the stop event");
            switch (one)
            {
                case TextDelta text:
                    Append(blocks, text.Text, thinking: false);
                    break;
                case ThinkingDelta thinking:
                    Append(blocks, thinking.Text, thinking: true);
                    break;
                case ToolCallStart start:
                    Require(start.Id.Length > 0 && !open.ContainsKey(start.Id) && !blocks.OfType<ToolCallBlock>().Any(call => string.Equals(call.Id, start.Id, StringComparison.Ordinal)), "a tool call id is used twice");
                    open[start.Id] = (blocks.Count, start.Name, new StringBuilder());
                    blocks.Add(new ToolCallBlock(start.Id, start.Name, string.Empty));
                    break;
                case ToolCallArgsDelta delta:
                    Require(open.TryGetValue(delta.Id, out var call), "arguments arrive for a tool call that is not open");
                    call.Arguments.Append(delta.Delta);
                    break;
                case ToolCallEnd end:
                    Require(open.Remove(end.Id, out var ended), "a tool call ends that is not open");
                    blocks[ended.Index] = new ToolCallBlock(end.Id, ended.Name, ended.Arguments.ToString());
                    break;
                case ThinkingSignature signed:
                    Sign(blocks, signed.Signature);
                    break;
                case OpaqueContent opaque:
                    if (opaque.Boundary)
                    {
                        // A switch of model: what the earlier model reasoned, called or kept is void (plan revision 62, C1).
                        Require(open.Count == 0, "a model switch inside a tool call");
                        blocks.RemoveAll(static block => block is ThinkingBlock or ToolCallBlock or OpaqueBlock);
                    }

                    blocks.Add(new OpaqueBlock(opaque.Json));
                    break;
                case Usage usage:
                    used = Add(used, usage);
                    break;
                case Timing or PromptProgress or ImageRendering:
                    // The server's speed and how far it read the prompt, for display; the answer is the same without them (C18, D-P8-74).
                    break;
                case AnswerImage or ImageOutput:
                    // An image counts as an answer. Only its accompanying text goes back to the model.
                    image = true;
                    break;
                case RequestSent sent:
                    // What left on the wire, for the journal; the answer is the same without it (V15).
                    body = Domain.Primitives.Sha256Digest.TryParse(sent.BodySha256, out Domain.Primitives.Sha256Digest parsed) ? parsed : body;
                    break;
                case Stop stopped:
                    stop = stopped.Reason;
                    break;
                case Error reported:
                    error = reported;
                    break;
                default:
                    Require(condition: false, "an event of an unknown kind");
                    break;
            }
        }

        if (error is null && (stop is null or StopReason.None))
        {
            throw new ProviderException(ErrorCodes.ProviderStreamIncomplete, "The model's response ended without a stop event.");
        }

        Require(open.Count == 0 || error is not null, "a tool call was never ended");
        blocks.RemoveAll(block => block is ToolCallBlock call && open.ContainsKey(call.Id));
        return new ModelResponse(new AssistantMessage(blocks), stop ?? StopReason.None, used.Input, used.Output, error, used.CachedInput, used.CacheWrite, used.CacheWriteLong, used.Reasoning) { RequestBody = body, HasImage = image };
    }

    /// <summary>The sum of two usage increments, member by member: cache writes and reasoning counted apart (the cost meter of 2026-12-03).</summary>
    private static Usage Add(Usage sum, Usage more) => new(
        sum.Input + more.Input,
        sum.Output + more.Output,
        sum.CachedInput + more.CachedInput,
        sum.CacheWrite + more.CacheWrite,
        sum.CacheWriteLong + more.CacheWriteLong,
        sum.Reasoning + more.Reasoning);

    private static void Require(bool condition, string problem)
    {
        if (!condition)
        {
            throw new ProviderException(ErrorCodes.ProviderResponseMalformed, $"The model's response is not well-formed: {problem}.");
        }
    }

    /// <summary>Signs the open thinking block, or a block of empty text when none is open; a signed block is closed.</summary>
    private static void Sign(List<AssistantBlock> blocks, string signature)
    {
        if (blocks.Count > 0 && blocks[^1] is ThinkingBlock { Signature: null } thought)
        {
            blocks[^1] = thought with { Signature = signature };
        }
        else
        {
            blocks.Add(new ThinkingBlock(string.Empty, signature));
        }
    }

    /// <summary>Adds text to the last block when it is of the same kind, and starts a new block otherwise; a signed thinking block takes no more.</summary>
    private static void Append(List<AssistantBlock> blocks, string text, bool thinking)
    {
        if (text.Length == 0)
        {
            return;
        }

        AssistantBlock? last = blocks.Count > 0 ? blocks[^1] : null;
        if (thinking && last is ThinkingBlock { Signature: null } thought)
        {
            blocks[^1] = new ThinkingBlock(thought.Text + text);
        }
        else if (!thinking && last is TextBlock said)
        {
            blocks[^1] = new TextBlock(said.Text + text);
        }
        else
        {
            blocks.Add(thinking ? new ThinkingBlock(text) : new TextBlock(text));
        }
    }
}
