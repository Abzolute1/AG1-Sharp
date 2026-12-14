using System.Buffers;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;

namespace Ag1.LiveSmoke;

/// <summary>
/// What every model request of the gate's Host passes through on its way to the real provider egress (the Host's seam
/// <c>ProviderComposition.ModelEgress</c>). In order, before a byte is sent: the request is read; the guard rails are checked on it
/// (model, effort, <c>max_tokens</c>, no fallback, the one endpoint); scenario e's fault is put in; the budget reserves for it or
/// refuses it. A refusal is raised as <c>AG1-PRV-016</c>, which the product does not retry, so the turn fails with the gate's words.
/// Then the request goes to the egress, which adds the key from the vault; the response's body is read through a
/// <see cref="TappedBody"/>, and when it closes the budget charges it and the transcript records it. Requests go one at a time.
/// </summary>
internal sealed class WireGuard : IEgressClient
{
    private readonly IEgressClient _egress;
    private readonly GateSettings _settings;
    private readonly TokenBudget _budget;
    private readonly Transcript _transcript;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, RequestFacts> _last = new(StringComparer.Ordinal);
    private GateStage _stage = GateStage.Idle;

    /// <summary>A guard in front of <paramref name="egress"/>.</summary>
    public WireGuard(IEgressClient egress, GateSettings settings, TokenBudget budget, Transcript transcript, TimeProvider time)
    {
        _egress = egress;
        _settings = settings;
        _budget = budget;
        _transcript = transcript;
        _time = time;
    }

    /// <summary>The stage the next requests are recorded under.</summary>
    public GateStage Stage
    {
        get
        {
            lock (_gate)
            {
                return _stage;
            }
        }

        set
        {
            lock (_gate)
            {
                _stage = value;
            }
        }
    }

    /// <summary>The first refusal of the budget or the request limit, when one came: the run stops there.</summary>
    public string? BudgetStop { get; private set; }

    /// <inheritdoc />
    public async Task<EgressResponse> SendAsync(EgressRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        GateStage stage = Stage;
        Exchange exchange = _transcript.Begin(stage);
        ReadOnlyMemory<byte> body = request.Body ?? ReadOnlyMemory<byte>.Empty;
        RequestFacts facts;
        try
        {
            facts = RequestFacts.Parse(body);
        }
        catch (JsonException)
        {
            throw Refuse(exchange, "the request body is not a JSON object");
        }

        Describe(exchange, request, facts, stage, body);
        if ((ReferenceEquals(stage, GateStage.Idle) ? "a model request came while no scenario was running" : GuardRails.Check(request, facts, _settings)) is { } broken)
        {
            throw Refuse(exchange, broken);
        }

        EgressRequest outgoing = request;
        if (stage.InvalidMaxTokens)
        {
            outgoing = request with { Body = WithMaxTokens(body, -1) };
            exchange.FaultInjected = true;
            exchange.MaxTokens = -1;
        }

        ReadOnlyMemory<byte> sent = outgoing.Body ?? ReadOnlyMemory<byte>.Empty;
        long maxTokens = facts.MaxTokens!.Value;
        if (stage.Cap?.TryOpen() is { } capped)
        {
            throw Refuse(exchange, exchange.CapStop = capped);
        }

        if (_budget.TryOpen(sent.Span, maxTokens, out long reserved) is { } over)
        {
            BudgetStop ??= over;
            exchange.Reserved = reserved;
            throw Refuse(exchange, over);
        }

        exchange.Reserved = reserved;
        long started = _time.GetTimestamp();
        EgressResponse response;
        try
        {
            response = await _egress.SendAsync(outgoing, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is Ag1Exception or OperationCanceledException or IOException or HttpRequestException)
        {
            exchange.Failure = failed.GetType().Name + ": " + SseMetaReader.Words(failed.Message);
            exchange.Charged = Charged(stage, _budget.Close(sent.Span, maxTokens, reserved, usage: null, complete: false, refusedBeforeGenerating: false));
            exchange.TotalMs = _time.GetElapsedTime(started).TotalMilliseconds;
            _transcript.Close(exchange);
            throw;
        }

        exchange.Status = response.Status;
        exchange.HeadersMs = _time.GetElapsedTime(started).TotalMilliseconds;
        exchange.RequestId = response.Header("request-id") ?? response.Header("x-request-id");
        exchange.RetryAfter = response.Header("retry-after");
        exchange.DiagnosisHeader = response.Header("anthropic-thinking-prefix-mismatch");
        var reader = new SseMetaReader(exchange, response.Status == 200, () => _time.GetElapsedTime(started).TotalMilliseconds, stage.OnFirstToken);
        byte[] kept = sent.ToArray();
        var tapped = new TappedBody(response, reader, _ =>
        {
            exchange.TotalMs = _time.GetElapsedTime(started).TotalMilliseconds;
            exchange.EndedEarly = response.Status == 200 && !exchange.Completed;
            bool refusedBeforeGenerating = response.Status is >= 400 and < 500 && exchange.Usage is null;
            exchange.Charged = Charged(stage, _budget.Close(kept, maxTokens, reserved, exchange.Usage, exchange.Completed, refusedBeforeGenerating));
            exchange.CostUsd = exchange.Usage is { } usage ? GateLimits.CostUsd(exchange.Completed ? usage : usage with { Output = Math.Max(usage.Output, maxTokens) }) : 0m;
            _transcript.Close(exchange);
        });
        return new EgressResponse(response.Status, response.Headers, tapped, NoExchange.Instance);
    }

    /// <summary><paramref name="body"/> with its top-level <c>max_tokens</c> replaced by <paramref name="value"/>, every other member as it was.</summary>
    public static byte[] WithMaxTokens(ReadOnlyMemory<byte> body, long value)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (JsonProperty member in document.RootElement.EnumerateObject())
            {
                if (string.Equals(member.Name, "max_tokens", StringComparison.Ordinal))
                {
                    writer.WriteNumber("max_tokens", value);
                }
                else
                {
                    member.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private void Describe(Exchange exchange, EgressRequest request, RequestFacts facts, GateStage stage, ReadOnlyMemory<byte> body)
    {
        (IReadOnlyList<string> tools, IReadOnlyList<string> found, IReadOnlyList<string> tail, string? rejection) = BodyProbe.Read(body, stage.Probes ?? []);
        exchange.Role = RequestRoles.Of(tools);
        exchange.ProbesFound = found;
        exchange.TailSections = tail;
        exchange.SummaryRejection = rejection;
        exchange.RequestBytes = facts.Bytes;
        exchange.Model = facts.Model;
        exchange.MaxTokens = facts.MaxTokens;
        exchange.Effort = facts.Effort;
        exchange.Thinking = facts.Thinking;
        exchange.Tools = facts.ToolCount;
        exchange.Messages = facts.Messages.Count;
        exchange.ThinkingBlocksSent = facts.ThinkingBlocksSent;
        exchange.ToolCallsSent = facts.ToolCallsSent;
        exchange.Betas = request.Headers.Where(static header => string.Equals(header.Key, "anthropic-beta", StringComparison.OrdinalIgnoreCase)).Select(static header => header.Value).FirstOrDefault();
        // A subagent's and a compaction's requests are conversations of their own beside the session's.
        string conversation = string.Equals(exchange.Role, RequestRoles.Main, StringComparison.Ordinal) ? stage.Conversation : stage.Conversation + "/" + exchange.Role;
        lock (_gate)
        {
            if (_last.TryGetValue(conversation, out RequestFacts? earlier))
            {
                exchange.Prefix = PrefixCheck.Compare(earlier, facts);
            }

            _last[conversation] = facts;
        }
    }

    /// <summary>Charges <paramref name="charge"/> to the stage's cap too, when it has one.</summary>
    private static long Charged(GateStage stage, long charge)
    {
        stage.Cap?.Charge(charge);
        return charge;
    }

    private Ag1Exception Refuse(Exchange exchange, string why)
    {
        exchange.Refused = why;
        _transcript.Close(exchange);
        return new Ag1Exception(ErrorCodes.ProviderRequestInvalid, "The live smoke gate sent nothing: " + why + ".");
    }

    /// <summary>The response's own exchange is closed by its body, which the tapped body disposes.</summary>
    private sealed class NoExchange : IDisposable
    {
        public static NoExchange Instance { get; } = new();

        public void Dispose()
        {
        }
    }
}
