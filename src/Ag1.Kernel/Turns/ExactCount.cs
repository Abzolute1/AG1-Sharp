using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The exact count of a request near the edge of the window (audit 2026-12-02, V13): where the session's model runs on a local server that
/// counts tokens with its own tokenizer, the text the OpenAI-compatible wire sends — the system prompt, the tool definitions and every
/// message it writes — is counted there, with a fixed allowance per message for the chat template's own tokens. It goes through the
/// existing token-count port, which asks only the session's own configured model endpoint and nothing else, and only for a local
/// OpenAI-compatible profile; with no count the estimate stands. The count is journaled with the request's compile.
/// </summary>
internal static class ExactCount
{
    /// <summary>The tokens a chat template adds around one message, at most, as the count allows for them.</summary>
    public const int TemplateTokensPerMessage = Context.Compiler.WireCounter.TemplateTokensPerMessage;

    /// <summary>
    /// <paramref name="compiled"/> with its exact count when its estimate is near the edge and the session's server gives one; otherwise
    /// <paramref name="compiled"/> as it is.
    /// </summary>
    public static async Task<CompiledContext> WithAsync(CompiledContext compiled, ITokenCounter? counter, ProviderProfile profile, CancellationToken cancellationToken)
    {
        if (counter is null || !profile.Local || profile.Protocol != ProviderProtocol.OpenAiCompat || !RequestGate.NearEdge(compiled))
        {
            return compiled;
        }

        ModelRequest request = compiled.Request;
        if (await counter.CountAsync(Text(request, profile), profile, cancellationToken).ConfigureAwait(false) is not { } count || count <= 0)
        {
            return compiled;
        }

        // A text tokenizer cannot see pixels. A live image action includes only the selected
        // reference and its instructions. Ordinary requests can have user and tool photos.
        long allowance = compiled.ImageAllowance ?? request.Messages.Sum(static message => message switch
        {
            UserMessage user => Pictures(user.Images),
            ToolResultMessage result => Pictures(result.Images),
            _ => 0L,
        });
        long exact = count + ((long)TemplateTokensPerMessage * (request.Messages.Count + 1)) + allowance;

        // The context panel's figures add up to what the gate decides by: the exact count from here on (context pass 2B).
        CompileReport? report = compiled.Compiled.Compile is { View: { } view } known ? known with { View = Context.Working.ViewBreakdown.Rescale(view, exact) } : compiled.Compiled.Compile;
        ContextCompiled with = compiled.Compiled with { Stats = compiled.Compiled.Stats with { ExactTokens = exact }, Compile = report };

        // The answer is given the room the count leaves (row D-P8-95), with the margin an estimate keeps: a count leaves out a template's tokens.
        return (compiled with { Events = [.. compiled.Events.Take(compiled.Events.Count - 1), with] }).WithRoomAfter(exact);
    }

    private static long Pictures(IReadOnlyList<ImagePart>? pictures) =>
        pictures?.Sum(static image => (long)ImageCost.Tokens(ImageWire.Local, image)) ?? 0L;

    /// <summary>The text the OpenAI-compatible wire sends for <paramref name="request"/>, in order: what the server's tokenizer counts.</summary>
    public static string Text(ModelRequest request, ProviderProfile profile)
    {
        bool replay = profile.Reasoning?.Replay == ReasoningReplay.ReasoningContentWithTools && request.Tools.Count > 0;
        var text = new StringBuilder(request.JoinedSystem());
        text.Append('\n').Append(Encoding.UTF8.GetString(ModelCodec.EncodeTools(request.Tools)));

        // A server on the owner's machine or network is sent every harness state where it stood, as what changed (2026-12-11).
        bool inPlace = profile.KeepsHarnessStates;
        IReadOnlyList<ModelMessage> messages = inPlace ? TailText.InPlace(request.Messages, TailText.LocalWholeAfter) : request.Messages;
        for (int index = 0; index < messages.Count; index++)
        {
            text.Append('\n');
            switch (messages[index])
            {
                case UserMessage user:
                    text.Append(user.Text);
                    break;
                case TailMessage tail when inPlace || index == messages.Count - 1:
                    text.Append(tail.Text);
                    break;
                case ToolResultMessage result:
                    text.Append(result.ToolCallId).Append('\n').Append(result.Content);
                    break;
                case AssistantMessage answer:
                    foreach (AssistantBlock block in answer.Blocks)
                    {
                        _ = block switch
                        {
                            TextBlock said => text.Append(said.Text),
                            ThinkingBlock thought when replay => text.Append(thought.Text),
                            ToolCallBlock call => text.Append(call.Id).Append(' ').Append(call.Name).Append(' ').Append(call.ArgumentsText),
                            _ => text,
                        };
                    }

                    break;
                default:
                    break;
            }
        }

        return text.ToString();
    }
}
