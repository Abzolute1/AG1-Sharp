using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Context;

/// <summary>
/// The configuration key of design spec §7.12: the digest of everything that decides the bytes of a request
/// besides the conversation — the provider profile, the model, the tool surface, the system prompt, the project's
/// standing instructions when the session has them, and what the
/// compiler works with. Requests under one key share a prefix (CV-1); a request under another key cannot, so a
/// changed key is a rebase from a canonical compile. How this build words a stub or a marker is not part of
/// the key: every form is stored when it is first produced, so another wording changes what is written from
/// then on and nothing that was sent before (CV-8).
/// </summary>
internal static class ConfigurationKey
{
    public static Sha256Digest Compute(KernelOptions options, ContextBudget budget, Sha256Digest toolSurface)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("compiler");

            // The budget, not the options it was derived from: options that clamp to the same values compile alike. The calibration
            // factor is not in it (audit 2026-12-02, V9): a new factor changes what is estimated, not a byte of what was sent, and
            // starting the ledger again for it would throw a compaction and every reduction away.
            writer.WriteNumber("leaseBudget", budget.LeaseBudget);
            writer.WriteNumber("lowWater", budget.LowWater);
            writer.WriteNumber("stubBudget", budget.StubBudget);
            writer.WriteNumber("stubLowWater", budget.StubLowWater);
            writer.WriteNumber("target", budget.Target);
            writer.WriteEndObject();
            writer.WriteString("model", options.Model);
            writer.WriteString("profile", options.ModelProfile);
            writer.WriteString("systemPrompt", SystemPrompt.Digest.ToString());
            writer.WriteString("toolSurface", toolSurface.ToString());

            // The project's instructions follow the system prompt in the head (2026-12-10): another text is another prefix. Named only
            // when there are some, so every key without them is the one it was.
            if (options.Instructions is { } instructions)
            {
                writer.WriteString("instructions", Contracts.Model.ModelCodec.SystemDigest(instructions.Framed()).ToString());
            }


            // How the provider's adapter lays the request out (V15): another layout is another prefix.
            writer.WriteString("wire", WireFormat.Of(options.Provider));

            // A provider that requires earlier reasoning back is compiled under other rules (no R3, no reasoning dropped on a rebase) and
            // sends other bytes. Named only when required, so every other key is the one it was.
            if (WireCounter.RequiresReasoning(options.Provider))
            {
                writer.WriteString("reasoningReplay", "reasoning_content_with_tools");
            }
            writer.WriteEndObject();
        }

        return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan));
    }
}
