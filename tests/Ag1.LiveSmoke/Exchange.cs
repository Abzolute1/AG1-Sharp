namespace Ag1.LiveSmoke;

/// <summary>
/// One model request of the run and what the provider did with it: one line of the transcript. The request side is read from the
/// body the Host built; the response side from the response's status and headers and from the server-sent events, metadata only. No
/// text of the conversation, no header of the request and no key is ever put here.
/// </summary>
internal sealed class Exchange
{
    /// <summary>The request's place in the run, from 1.</summary>
    public int Index { get; init; }

    /// <summary>The scenario that sent it.</summary>
    public string Scenario { get; init; } = string.Empty;

    /// <summary>The conversation it belongs to, as the gate names it.</summary>
    public string Conversation { get; init; } = string.Empty;

    /// <summary>The body's length in bytes.</summary>
    public long RequestBytes { get; set; }

    /// <summary>The request's <c>model</c>.</summary>
    public string? Model { get; set; }

    /// <summary>The request's <c>max_tokens</c>, as sent.</summary>
    public long? MaxTokens { get; set; }

    /// <summary>The request's <c>output_config.effort</c>.</summary>
    public string? Effort { get; set; }

    /// <summary>The request's <c>thinking</c> object, as JSON.</summary>
    public string? Thinking { get; set; }

    /// <summary>The request's <c>anthropic-beta</c> header.</summary>
    public string? Betas { get; set; }

    /// <summary>How many tools it offered.</summary>
    public int Tools { get; set; }

    /// <summary>How many messages its history had.</summary>
    public int Messages { get; set; }

    /// <summary>How many thinking blocks it replayed.</summary>
    public int ThinkingBlocksSent { get; set; }

    /// <summary>The tools its history shows called.</summary>
    public IReadOnlyList<string> ToolCallsSent { get; set; } = [];

    /// <summary><c>stable</c>, or where it departs from the conversation's previous request; null for a conversation's first.</summary>
    public string? Prefix { get; set; }

    /// <summary>What the budget reserved for it.</summary>
    public long Reserved { get; set; }

    /// <summary>Whether the gate made its <c>max_tokens</c> invalid on purpose (scenario e).</summary>
    public bool FaultInjected { get; set; }

    /// <summary>Why the gate did not send it; null when it was sent.</summary>
    public string? Refused { get; set; }

    /// <summary>Why the exchange failed below HTTP, when it did.</summary>
    public string? Failure { get; set; }

    /// <summary>The HTTP status.</summary>
    public int? Status { get; set; }

    /// <summary>The <c>request-id</c> header, or the error body's <c>request_id</c>.</summary>
    public string? RequestId { get; set; }

    /// <summary>The <c>retry-after</c> header, when there is one.</summary>
    public string? RetryAfter { get; set; }

    /// <summary>The unpublished <c>anthropic-thinking-prefix-mismatch</c> header, when there is one.</summary>
    public string? DiagnosisHeader { get; set; }

    /// <summary><c>message_start.message.id</c>.</summary>
    public string? MessageId { get; set; }

    /// <summary><c>message_start.message.model</c>: the model that answered.</summary>
    public string? ResponseModel { get; set; }

    /// <summary><c>message_delta.delta.stop_reason</c>.</summary>
    public string? StopReason { get; set; }

    /// <summary><c>message_delta.delta.stop_details</c>, as JSON, when not null.</summary>
    public string? StopDetails { get; set; }

    /// <summary>The usage of <c>message_start</c>.</summary>
    public UsageFigures? UsageAtStart { get; set; }

    /// <summary>The usage once the response ended: <c>message_start</c>'s merged with every <c>message_delta</c>'s.</summary>
    public UsageFigures? Usage { get; set; }

    /// <summary>Usage members other than the token counts, as <c>name=json</c>.</summary>
    public List<string> UsageOther { get; } = [];

    /// <summary>Whether the response carried <c>input_transformations</c> at all.</summary>
    public bool TransformationsReported { get; set; }

    /// <summary>Its entries.</summary>
    public List<Transformation> Transformations { get; } = [];

    /// <summary>The type of each content block, in order.</summary>
    public List<string> BlockTypes { get; } = [];

    /// <summary>Events, blocks, deltas and members the gate does not know, as the response gave them.</summary>
    public List<string> Unrecognized { get; } = [];

    /// <summary>How many <c>ping</c> events came.</summary>
    public int Pings { get; set; }

    /// <summary>The provider's <c>error.type</c>.</summary>
    public string? ErrorType { get; set; }

    /// <summary>The provider's <c>error.message</c>, redacted and cut at 512 characters.</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Milliseconds from sending to the response's headers.</summary>
    public double? HeadersMs { get; set; }

    /// <summary>Milliseconds from sending to the first <c>content_block_start</c>.</summary>
    public double? FirstBlockMs { get; set; }

    /// <summary>Milliseconds from sending to the first <c>content_block_delta</c>: the time to first token.</summary>
    public double? FirstTokenMs { get; set; }

    /// <summary>Milliseconds from sending to the end of the body.</summary>
    public double? TotalMs { get; set; }

    /// <summary>Whether <c>message_stop</c> came.</summary>
    public bool Completed { get; set; }

    /// <summary>Whether the body was closed before <c>message_stop</c>: the stream ended early.</summary>
    public bool EndedEarly { get; set; }

    /// <summary>What the budget charged for it.</summary>
    public long Charged { get; set; }

    /// <summary>What it cost at list price, in USD, from its usage.</summary>
    public decimal CostUsd { get; set; }

    /// <summary><c>usage.output_tokens_details.thinking_tokens</c>, when the response reported it.</summary>
    public long? ThinkingTokens { get; set; }

    /// <summary>Whose request it is, read from the tools it offers: <c>main</c>, <c>child</c> (a subagent) or <c>summary</c> (a compaction's).</summary>
    public string Role { get; set; } = RequestRoles.Main;

    /// <summary>The names of the stage's probes (<see cref="GateStage.Probes"/>) whose text the body's strings contain.</summary>
    public IReadOnlyList<string> ProbesFound { get; set; } = [];

    /// <summary>The harness-state sections (such as <c>todo</c>) the body's last message shows.</summary>
    public IReadOnlyList<string> TailSections { get; set; } = [];

    /// <summary>A compaction request's own words on why the previous summary was rejected, when it has them.</summary>
    public string? SummaryRejection { get; set; }

    /// <summary>Why the scenario's own cap refused it, when it did (the run goes on with the next scenario).</summary>
    public string? CapStop { get; set; }
}
