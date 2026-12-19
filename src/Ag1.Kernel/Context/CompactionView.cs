using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Context;

/// <summary>
/// What a summarising compaction asks of the session's conversation (P4.4 contract 13; plan revision 48, C5, C7, C8):
/// the cut, the messages before it as the context holds them, and what they cost. It reads the assembler's own
/// conversation, ledger and forms, which it is given by reference, so it always sees them as they are now.
/// </summary>
internal sealed class CompactionView
{
    private readonly List<BranchItem> _branch;
    private readonly Sessions.SessionRecord _record;
    private readonly ContextBudget _budget;
    private readonly FormStore _store;
    private readonly IFormRenderer? _renderer;
    private readonly string _boundary;
    private readonly Func<CompactionSummary?> _summary;

    public CompactionView(List<BranchItem> branch, Sessions.SessionRecord record, ContextBudget budget, FormStore store, IFormRenderer? renderer, string boundary, Func<CompactionSummary?> summary)
    {
        _branch = branch;
        _record = record;
        _budget = budget;
        _store = store;
        _renderer = renderer;
        _boundary = boundary;
        _summary = summary;
    }

    /// <summary>
    /// The cut of a compaction that keeps the newest <paramref name="keepTokens"/> estimated tokens verbatim (plan
    /// revision 48, C5): the message before the kept part, moved earlier until the first kept message is not a tool
    /// result. 0 when nothing would be summarised.
    /// </summary>
    public long CutFor(int keepTokens)
    {
        int kept = 0;
        int from = _branch.Count;
        while (from > 0 && kept < keepTokens)
        {
            from--;
            kept += TokensOf(_branch[from]);
        }

        // Keep the latest steering message verbatim along with the original prompt.
        // An earlier turn's updates can be summarised normally.
        int latest = _branch.FindLastIndex(static item => item is UserItem);
        if (latest >= 0 && _branch[latest] is UserItem { IsUpdate: true })
        {
            from = Math.Min(from, latest);
        }

        // Never a result apart from its call, nor an answer apart from the tail it was written after (V1).
        while (from > 0 && from < _branch.Count && (_branch[from] is ResultItem || (_branch[from] is AssistantItem && _branch[from - 1] is TailItem)))
        {
            from--;
        }

        // A leased result and its call are protected, and R7 never covers them (plan revision 48, R6).
        var leased = new HashSet<string>(_record.Shelf.ActiveLeases.Select(static lease => lease.ArtifactId.ToString()), StringComparer.Ordinal);
        int firstLeased = _branch.FindIndex(item => item is ResultItem { Stored: { } stored } && leased.Contains(stored.ArtifactId));
        if (firstLeased >= 0)
        {
            string callId = ((ResultItem)_branch[firstLeased]).CallId;
            int call = _branch.FindLastIndex(firstLeased, item => item is AssistantItem answer && answer.Message.Blocks.OfType<ToolCallBlock>().Any(block => string.Equals(block.Id, callId, StringComparison.Ordinal)));
            from = Math.Min(from, call >= 0 ? call : firstLeased);
        }

        return from <= 0 ? 0 : _branch[from - 1].Seq;
    }

    /// <summary>
    /// The conversation up to <paramref name="cut"/> as the context holds it now: the summary of an earlier compaction
    /// first when there is one, then each message at its rung, every form one that exists already (C7, CV-8).
    /// </summary>
    public IReadOnlyList<ModelMessage> Before(long cut)
    {
        var messages = new List<ModelMessage>();
        if (_summary() is { } earlier)
        {
            messages.Add(_renderer?.Summary(earlier, _boundary) ?? FormRenderer.Default.Summary(earlier, _boundary));
        }

        CompileOptions options = new(_budget, 0, _boundary, Store: _store, Renderer: _renderer);
        foreach (BranchItem item in _branch.Where(item => item.Seq <= cut))
        {
            if (ContextCompiler.Projection(item, _record.Ledger.GetValueOrDefault(item.Seq, Rung.Verbatim), options).Message is { } message)
            {
                messages.Add(message);
            }
        }

        return messages;
    }

    /// <summary>
    /// The user's message a compaction up to <paramref name="cut"/> leaves verbatim after its summary (audit 2026-12-02, V7): the
    /// message of the turn it runs in, when the cut covers it. What the user asked for now is never summarised.
    /// </summary>
    public long? PinnedFor(long cut) =>
        _branch.LastOrDefault(static item => item is UserItem { IsUpdate: false }) is { } current && current.Seq <= cut ? current.Seq : null;

    /// <summary>The estimated tokens the messages up to <paramref name="cut"/> hold now and a summary of them takes away, an earlier summary included.</summary>
    public long TokensUpTo(long cut)
    {
        long? pinned = PinnedFor(cut);
        return _branch.Where(item => item.Seq <= cut && item.Seq != pinned).Sum(TokensOf) + (_summary() is { } earlier ? TokensOf(earlier) : 0);
    }

    /// <summary>The estimated tokens of <paramref name="summary"/>'s marker.</summary>
    public int TokensOf(CompactionSummary summary) => _budget.EstimateTokens((_renderer?.Summary(summary, _boundary) ?? FormRenderer.Default.Summary(summary, _boundary)).Text.Length);

    /// <summary>The estimated tokens of <paramref name="text"/>.</summary>
    public int TokensOf(string text) => _budget.EstimateTokens(text.Length);

    /// <summary>The estimated tokens of <paramref name="message"/>, everything it holds counted (V14).</summary>
    public long TokensOf(ModelMessage message) => SummaryTokens(message, _budget);

    /// <summary>
    /// SummaryInput expands archived tool results as user messages. They still contain tables, timestamps and
    /// identifiers. On small local windows, count those digits and the template before grouping a summary part.
    /// </summary>
    internal static long SummaryTokens(ModelMessage message, ContextBudget budget)
    {
        int units = Projected.UnitsOf(message);
        if (!budget.SmallLocalWindow)
        {
            return budget.EstimateTokens(units);
        }

        string text = message switch
        {
            UserMessage user => user.Text,
            ToolResultMessage result => result.Content,
            TailMessage tail => tail.Text,
            _ => string.Empty,
        };
        int adjusted = WireCounter.LocalTextUnits(text);
        int tokens = budget.EstimateTokens(units - text.Length + adjusted);
        if (adjusted > text.Length)
        {
            // An average learned from prose can underestimate a freshly expanded, densely numbered archive.
            tokens = Math.Max(tokens, (text.Length + 1) / 2);
        }

        return tokens + WireCounter.TemplateTokensPerMessage;
    }

    /// <summary>The session's envelope boundary.</summary>
    public string Boundary => _boundary;

    private int TokensOf(BranchItem item)
    {
        CompileOptions options = new(_budget, 0, _boundary, Store: _store, Renderer: _renderer);
        Projected form = ContextCompiler.Projection(item, _record.Ledger.GetValueOrDefault(item.Seq, Rung.Verbatim), options);
        return form.Message is null ? 0 : _budget.EstimateTokens(form.Units);
    }
}
