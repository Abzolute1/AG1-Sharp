using System.Text;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Execution;

/// <summary>
/// The <c>artifact</c> tool's calls (P4.4 contract 6; plan revision 38, S2). <c>list</c>, <c>read</c> and
/// <c>search</c> change nothing and read the stored bytes by their digest, rendering nothing (CV-8); <c>lease</c> and
/// <c>release</c> become <c>lease.granted</c> and <c>lease.released</c>, whose limits the journal keeps (D6).
/// </summary>
internal sealed class ArtifactCalls
{
    private const int MinPage = 2_048, MaxPage = 32_768, DefaultPage = 16_384;
    private const int DefaultHits = 12, MaxHits = 50;
    private const int DefaultMinutes = 120, MinMinutes = 1, MaxMinutes = 1_440;
    private const int MaxListed = 100;

    private readonly ExecutionScope _scope;

    public ArtifactCalls(ExecutionScope scope) => _scope = scope;

    private ArtifactShelf Shelf => _scope.Record.Shelf;

    public async Task<KernelPlan> PlanAsync(JsonElement arguments)
    {
        switch (Text(arguments, "op"))
        {
            case "read":
                return new KernelPlan([], await ReadAsync(Find(arguments), arguments).ConfigureAwait(false));
            case "search":
                return new KernelPlan([], await SearchAsync(arguments).ConfigureAwait(false));
            case "lease":
                ArtifactRecorded leased = Find(arguments);
                if (leased.Kind != ArtifactKind.Result)
                {
                    throw Invalid($"Artifact {leased.ArtifactId} is a {CognitionJson.Word(leased.Kind)}; only a tool result's artifact can be leased.");
                }

                int minutes = Math.Clamp(Number(arguments, "minutes") ?? DefaultMinutes, MinMinutes, MaxMinutes);
                bool renewed = Shelf.ActiveLease(leased.ArtifactId) is not null;
                RequireLeaseRoom(leased);
                return new KernelPlan([new LeaseGranted(leased.ArtifactId, minutes)], CognitionJson.Build(writer =>
                {
                    writer.WriteStartObject("lease");
                    writer.WriteString("artifact", leased.ArtifactId.ToString());
                    writer.WriteNumber("minutes", minutes);
                    writer.WriteBoolean("renewed", renewed);
                    writer.WriteEndObject();
                }));
            case "release":
                ArtifactRecorded released = Find(arguments);
                return new KernelPlan([new LeaseReleased(released.ArtifactId, LeaseRelease.Released)], CognitionJson.Build(writer => writer.WriteString("released", released.ArtifactId.ToString())));
            default:
                return new KernelPlan([], List());
        }
    }

    private static ToolException Invalid(string message) => new(ErrorCodes.ToolArgumentsInvalid, message);

    /// <summary>
    /// A lease is granted only when the context can keep it (audit 2026-12-02, V10): the leased results together take at most the
    /// lease budget, a tenth of the working target. Each is counted at its stored size in bytes and an envelope's and a call's worth
    /// more, as UTF-16 units (a byte count is never below the unit count), so that a lease granted here is one the compiler keeps
    /// whole; a later change of the window can still leave one out, newest first, as the compiler's own rule says.
    /// </summary>
    private void RequireLeaseRoom(ArtifactRecorded leased)
    {
        ContextBudget budget = Budget();
        long Cost(ArtifactRecorded artifact) => budget.EstimateTokens((int)Math.Min(int.MaxValue - EnvelopeUnits, artifact.Bytes) + EnvelopeUnits);
        long held = Shelf.ActiveLeases.Where(lease => lease.ArtifactId != leased.ArtifactId).Select(lease => Shelf.Artifact(lease.ArtifactId)).OfType<ArtifactRecorded>().Sum(Cost);
        long cost = Cost(leased);
        if (held + cost > budget.LeaseBudget)
        {
            throw new ToolException(
                ErrorCodes.ContextTooLarge,
                $"Not leased: artifact {leased.ArtifactId} would take about {cost} tokens and the leases already held {held}, more than the {budget.LeaseBudget} tokens leases may keep in context (a tenth of the working target). Release a lease, or read the part you need with op read.");
        }
    }

    /// <summary>The session's context budget, with the calibration its estimates use now.</summary>
    private ContextBudget Budget()
    {
        KernelOptions options = _scope.Options;
        CalibrationRecord calibration = _scope.Record.Calibration;
        decimal factor = options.CalibrateTokens
            ? calibration.Drifted ? calibration.Taken : calibration.Effective
            : options.Context.Calibration;
        return Context.Calibration.Budget(options, factor);
    }

    /// <summary>
    /// The most bytes a page may have so that, read back, it stays in the conversation (2026-12-03): three quarters of what one result
    /// may keep (<see cref="ContextBudget.ResultCap"/>, a quarter of the target), less its envelope. A page above
    /// the cap was stored again the moment it arrived, so a small window read the same page over and over and never saw it.
    /// A UTF-8 byte is at most one UTF-16 unit, so the bytes bound the units the estimate counts.
    /// </summary>
    private static int PageLimit(ContextBudget budget)
    {
        long units = (long)Math.Floor(budget.ResultCap * 3m / budget.Calibration) * 3 / 4 - EnvelopeUnits;
        while (units > MinPage && budget.EstimateTokens((int)Math.Min(int.MaxValue, units + EnvelopeUnits)) > budget.ResultCap * 3 / 4)
        {
            units -= 256;
        }

        return (int)Math.Clamp(units, MinPage, MaxPage);
    }

    /// <summary>The UTF-16 units a result's envelope and its call add to its stored text, at most.</summary>
    private const int EnvelopeUnits = 512;

    private static string? Text(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement arguments, string name) =>
        arguments.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    /// <summary>The artifact <c>id</c> names, which must be one of this session's.</summary>
    private ArtifactRecorded Find(JsonElement arguments)
    {
        string? text = Text(arguments, "id");
        ArtifactRecorded found = ArtifactId.TryParse(text, out ArtifactId id)
            ? Shelf.Artifact(id) ?? throw Invalid($"This session has no artifact {id}; op list shows its artifacts.")
            : throw Invalid("id is not an artifact id (art_...).");

        // A long command output older than the session's room for them is no longer read back (2026-12-11).
        return KeptOutput.Dropped(Shelf, found) ? throw Invalid(KeptOutput.DroppedWords(found)) : found;
    }

    private JsonElement List() => CognitionJson.Build(writer =>
    {
        ArtifactRecorded[] all = [.. Shelf.Newest];
        writer.WriteStartArray("artifacts");
        foreach (ArtifactRecorded artifact in all.Take(MaxListed))
        {
            writer.WriteStartObject();
            writer.WriteString("id", artifact.ArtifactId.ToString());
            writer.WriteString("kind", CognitionJson.Word(artifact.Kind));
            writer.WriteString("tool", artifact.Tool);
            writer.WriteNumber("bytes", artifact.Bytes);
            if (artifact.FileReference is { } file)
            {
                writer.WriteString("file", file);
                writer.WriteString("lines", artifact.Lines);
            }

            if (Shelf.ActiveLease(artifact.ArtifactId) is { } lease)
            {
                writer.WriteString("leasedUntil", lease.ExpiresUtc.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteNumber("more", Math.Max(0, all.Length - MaxListed));
    });

    private async Task<JsonElement> ReadAsync(ArtifactRecorded artifact, JsonElement arguments)
    {
        byte[] content = await ArtifactContent.ReadAsync(_scope.Ports.Blobs, artifact, CancellationToken.None).ConfigureAwait(false);
        ContextBudget budget = Budget();
        if (_scope.Record.Working.Current is { } working && working.Ceiling < budget.Target)
        {
            budget = budget.WithMarks((int)working.Ceiling, (int)working.LowWater);
        }

        // Bound the numbered text as it will actually appear. A raw byte limit misses
        // both the cost of the line numbers and dense data on a small local wire.
        WireCounter wire = WireCounter.For(_scope.Options.Provider);
        bool Fits(string text) => budget.EstimateTokens(wire.ResultUnits(text, budget) + EnvelopeUnits)
            + (budget.SmallLocalWindow ? 2 * WireCounter.TemplateTokensPerMessage : 0) <= budget.ResultCap * 9 / 10;

        if (Text(arguments, "lines") is { } lines)
        {
            return ArtifactLines.Read(artifact, content, lines, PageLimit(budget), Fits);
        }

        int requested = Number(arguments, "offset") ?? 0;
        if (requested > content.Length)
        {
            throw Invalid($"Artifact {artifact.ArtifactId} holds {content.Length} bytes; offset {requested} is past its end.");
        }

        // A page starts and ends on whole UTF-8 characters: a continuation byte is never its first or its last.
        // The schema bounds length to MinPage..MaxPage; a small context window takes less, and the result says so (2026-12-10).
        int asked = Number(arguments, "length") ?? DefaultPage;
        int page = Math.Clamp(Math.Min(asked, PageLimit(budget)), MinPage, MaxPage);
        int start = Boundary(content, requested);
        int end = Boundary(content, start + Math.Min(content.Length - start, page));
        string text = Encoding.UTF8.GetString(content, start, end - start);
        while (page > ArtifactLines.MinimumSlice && !Fits(text))
        {
            page = ArtifactLines.Smaller(Math.Min(end - start, page));
            end = Boundary(content, start + page);
            text = Encoding.UTF8.GetString(content, start, end - start);
        }

        return CognitionJson.Build(writer =>
        {
            if (page < asked && arguments.TryGetProperty("length", out _) && start + page < content.Length)
            {
                writer.WriteNumber("fits", page);
            }

            writer.WriteString("artifact", artifact.ArtifactId.ToString());
            writer.WriteNumber("offset", start);
            writer.WriteNumber("bytes", end - start);
            writer.WriteNumber("total", content.Length);
            if (end < content.Length)
            {
                writer.WriteNumber("next", end);
            }
            else
            {
                writer.WriteNull("next");
            }

            writer.WriteString("text", text);
        });
    }

    /// <summary>The first position at or after <paramref name="position"/> that is not inside a UTF-8 character.</summary>
    private static int Boundary(byte[] content, int position)
    {
        while (position < content.Length && (content[position] & 0xC0) == 0x80)
        {
            position++;
        }

        return position;
    }

    private Task<JsonElement> SearchAsync(JsonElement arguments)
    {
        string query = Text(arguments, "query")!;
        int limit = Math.Clamp(Number(arguments, "limit") ?? DefaultHits, 1, MaxHits);

        // An archive holds what left the view as it was sent, stubs and markers that name other artifacts among it: searched when it is
        // named, never with all the others, where every hit would be found twice (CV-7; audit 2026-12-02, X4).
        // A previous search or listing is another index, not a new copy of the evidence.
        IEnumerable<ArtifactRecorded> searched = arguments.TryGetProperty("id", out _)
            ? [Find(arguments)]
            : Shelf.Newest.Where(static artifact => !Archive.Is(artifact)
                && artifact is not { Kind: ArtifactKind.Result, Tool: KernelTools.Artifact }).Except(KeptOutput.DroppedOf(Shelf));
        return ArtifactSearch.RunAsync(_scope.Ports.Blobs, searched, query, limit, CancellationToken.None);
    }
}
