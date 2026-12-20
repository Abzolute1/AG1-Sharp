using System.Text;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// One turn (design spec P3.4 contract 6): admit, then compile a request, ask the model, run the tool calls
/// of its answer in order, and repeat until the model is done, the turn is cancelled, or a request limit is
/// reached: a goal's at work, or one the options set; a plain turn has none (row D-P8-122). Every request and every
/// response is journaled; the response's raw events are stored as a blob.
/// </summary>
internal sealed class TurnRunner
{
    /// <summary>The longest prompt, in UTF-16 units; a goal's statement is the prompt of its first turn (row D-P8-119).</summary>
    internal const int MaxPromptChars = 400_000;
    private readonly TurnHistory _history;

    /// <summary>How many turn ends in a row with the same stall triple stall a goal (contract 12).</summary>
    private const int NoProgressTurns = 3;

    private readonly SessionJournal _journal;
    private readonly KernelPorts _ports;
    private readonly KernelOptions _options;
    private readonly IApprovalPresenter _presenter;
    private readonly ContextAssembler _assembler;
    private readonly Memory.MemoryInjection _memory = new();
    private readonly InspectionTable _inspection = new();
    private readonly KnownStates _states = new();
    private readonly RequestNotes _notes = new();
    private string _prompt = string.Empty;
    private IReadOnlyList<string> _episodes = [];
    private readonly ToolResultResolver _results;
    private readonly ISessionObserver? _observer;
    private readonly PolicyWatch _watch;
    private readonly OwnerJobStops? _stops;
    private readonly ModelExchange _exchange;
    private int _requests;
    private string _text = string.Empty;
    private OperationExecutor? _executor;
    private CompiledContext? _lastCompiled;
    private ContextHead? _imageHead;
    private bool _capacityTried;
    private int _emptyFollowUp;
    private AnswerRun? _answers;

    public TurnRunner(SessionJournal journal, KernelPorts ports, KernelOptions options, IApprovalPresenter presenter, ContextAssembler assembler, ToolResultResolver results, ISessionObserver? observer, PolicyWatch? watch = null, OwnerJobStops? stops = null)
    {
        _journal = journal;
        _history = new TurnHistory(journal, ports, assembler);
        _ports = ports;
        _options = options;
        _presenter = presenter;
        _assembler = assembler;
        _results = results;
        _observer = observer;
        _watch = watch ?? new PolicyWatch();
        _stops = stops;
        _exchange = new ModelExchange(journal, ports, options, observer);
    }

    private SessionRecord Record => _journal.Record;

    /// <summary>Whether the harness starts this turn to carry the goal on (plan revision 171): its start says which of the goal's turns it is.</summary>
    public bool ContinuesGoal { get; init; }

    /// <summary>The reply of the open offer the owner pressed to send this turn's prompt, if they did (the decision card of 2026-12-10).</summary>
    public OfferPick? Pick { get; init; }

    /// <summary>The owner's image tool choice for this message. Never inherited by automatic steps.</summary>
    public TurnPictures Pictures { get; init; }

    /// <summary>Told the turn's id once its start is journaled, before the model is asked (2026-12-11: an owner's message to a goal is then given).</summary>
    public Action<TurnId>? Started { get; init; }

    /// <summary>Owner text that waits for this turn's next request boundary.</summary>
    public TurnSteering Steering { get; } = new();

    /// <summary>
    /// Runs one turn. <paramref name="beforeModel"/>, when given, runs once the turn is admitted and before the model is
    /// first asked, as a goal's start does (plan revision 43, G2); when it fails the turn ends failed with its code
    /// and the model is not asked.
    /// </summary>
    public async Task<TurnResult> RunAsync(string prompt, CancellationToken cancellationToken, Func<ExecutionScope, OperationExecutor, CancellationToken, Task>? beforeModel = null)
    {
        HashSet<OperationId> before = Unexpected.Open(Record);
        ExecutionScope scope = await AdmitAsync(prompt, cancellationToken).ConfigureAwait(false);
        var executor = new OperationExecutor(scope);
        _executor = executor;
        TurnOutcome outcome;
        ErrorCode? error = null;
        string? said = null;
        try
        {
            if (beforeModel is not null)
            {
                await beforeModel(scope, executor, cancellationToken).ConfigureAwait(false);
            }

            await _notes.StartAsync(Record, _ports.Blobs, cancellationToken).ConfigureAwait(false);

            // An Ultra turn's structure is the Kernel's: its gate sees every call (parallel subagents of 2026-12-03).
            _answers = new AnswerRun(Record, _options, _assembler, _results, _observer, turn => _history.RecordAsync(turn)) { Ultra = _options.UltraInForce ? new Ultra.UltraTurn(scope, _observer, _options.AgentsInForce) : null };
            outcome = await LoopAsync(scope, new ToolCallRunner(scope, executor) { Gate = _answers.Ultra }, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = TurnOutcome.Cancelled;
        }
        catch (Goals.PlanOfferMadeException)
        {
            outcome = TurnOutcome.EndTurn;
        }
        catch (Ag1Exception failed)
        {
            outcome = TurnOutcome.Failed;
            error = failed.Code;
            said = TurnFailure.Said(failed);
            TurnFailure.Tell(_observer, Record.SessionId, scope.TurnId, failed.Code, said, failed);
        }
        catch (Exception defect) when (!Unexpected.IsFatal(defect))
        {
            // A defect of the harness (§7.2, Bug) fails this turn and no other: the turn still ends, so the session takes
            // its next prompt (audit 2026-12-02 K2); it says what it was, and the Host's log keeps its stack (2026-12-13).
            outcome = TurnOutcome.Failed;
            error = ErrorCodes.Unspecified;
            said = TurnFailure.Defect(defect);
            TurnFailure.Tell(_observer, Record.SessionId, scope.TurnId, ErrorCodes.Unspecified, said, defect);
        }

        // Nothing of the turn's own is left running: an operation a failure left open is settled before the turn ends.
        await Unexpected.SettleOpenAsync(_journal, before).ConfigureAwait(false);
        await DecisionOffer.FollowAsync(new DecisionOffer(_journal, _ports, _options, _observer), ContinuesGoal, outcome, executor.BlockedOnApproval, scope.TurnId, _requests, _text, cancellationToken).ConfigureAwait(false);
        await _journal.AppendAsync(await EndingAsync(scope.TurnId, outcome).ConfigureAwait(false)).ConfigureAwait(false);
        return new TurnResult(scope.TurnId, outcome, _requests, _text, error, executor.BlockedOnApproval, said);
    }

    /// <summary>
    /// The batch that ends a turn: <c>turn.ended</c>, with the goal's stall triple while the session has a goal, and
    /// <c>goal.stalled{NoProgress}</c> after it when the triple brings an executing or verifying goal to its third
    /// unchanged turn end (plan revision 44, G7; schema 6, D7). Only a turn that ended normally and ran a tool call carries
    /// the triple and counts: a failed, cancelled or cut-off turn, or an answer without a call, says nothing of progress
    /// (audit 2026-12-02 G10). A turn cut at its request limit counts as one that ended normally (plan revision 171): its work goes
    /// on in the next turn by itself, and fifty requests that changed nothing are no progress.
    /// </summary>
    private async Task<EventPayload[]> EndingAsync(TurnId turn, TurnOutcome outcome)
    {
        if (Record.ActiveGoal is not { } goal || outcome is not (TurnOutcome.EndTurn or TurnOutcome.RequestLimit) || _answers is not { RanCalls: true })
        {
            return [new TurnEnded(turn, outcome)];
        }

        StallTriple triple = await StallTriple.OfAsync(Record, goal, _ports.ToolHost, CancellationToken.None).ConfigureAwait(false);
        var ended = new TurnEnded(turn, outcome, triple.Source, triple.Verification, triple.Progress);
        return goal.CountWith((triple.Source, triple.Verification, triple.Progress)) >= NoProgressTurns && goal.Phase is GoalPhase.Executing or GoalPhase.Verifying
            ? [ended, new GoalStalled(goal.Id, StallReason.NoProgress)]
            : [ended];
    }

    /// <summary>
    /// Admission: what the turn may use is fixed here — the tiers and interpreters, the policy, the tool surface —
    /// and recorded with the turn's start.
    /// </summary>
    private async Task<ExecutionScope> AdmitAsync(string prompt, CancellationToken cancellationToken)
    {
        TurnAdmission.Validate(Record, prompt);
        _imageHead = Pictures.Tool is { Required: true } images && Record.ActiveGoal is null
            ? ContextHead.ForImage(_ports.Catalog, _options, images, Pictures.Uploaded is not null) : null;

        ToolHostEnvironment environment = await _ports.ToolHost.DescribeAsync(Record.SessionId, Record.WorkspaceId, cancellationToken).ConfigureAwait(false);
        (PolicyDocument policy, _) = await PolicyReader.LoadAsync(_ports.Reader, cancellationToken).ConfigureAwait(false);
        if (policy.Revision != Record.PolicyRevision)
        {
            await _journal.AppendAsync(new SessionPolicyChanged(policy.Revision)).ConfigureAwait(false);
        }

        BlobReference stored = await ReceiptStore.StoreAsync(_ports.Blobs, Encoding.UTF8.GetBytes(prompt)).ConfigureAwait(false);
        TurnId turn = TurnId.New(_ports.Ids);

        // The user's message is recorded in the batch that starts its turn, with the offer it answers, and every lease that has expired
        // is released in it: the journal admits no turn while one is active (revision 38, S2).
        _assembler.AddPrompt(prompt);
        _prompt = prompt;
        try
        {
            EventPayload[] expired = [.. Record.Shelf.ExpiredAt(_ports.Time.GetUtcNow()).Select(static lease => new LeaseReleased(lease.ArtifactId, LeaseRelease.Expired))];
            int? goalTurn = ContinuesGoal && Record.ActiveGoal is { } goal ? goal.Turns + 1 : null;
            await _history.RecordAsync(turn, [.. expired, new TurnStarted(turn, stored.Digest, stored.Size, _imageHead?.ToolSurface ?? _assembler.ToolSurface, Record.PolicyRevision, goalTurn) { UploadedImage = Pictures.Uploaded }, .. Record.Offers.Answers(turn, prompt, Pick, ContinuesGoal), .. Skills.SkillTurn.Events(prompt, _options.Skills, ContinuesGoal, Record.Context.Skills.Names)]).ConfigureAwait(false);
        }
        catch
        {
            _assembler.DropLast();
            throw;
        }

        Steering.Open(turn);
        Started?.Invoke(turn);
        return new ExecutionScope(_journal, _ports, _options, _presenter, policy, environment, turn, _watch) { Hidden = _imageHead?.Hidden ?? _assembler.Hidden };
    }

    private async Task<TurnOutcome> LoopAsync(ExecutionScope scope, ToolCallRunner calls, CancellationToken cancellationToken)
    {
        int cutOffs = 0;
        bool goalTurn = Record.ActiveGoal is not null;
        for (int number = 1; number <= RequestCap.For(_options, Record) && number < int.MaxValue; number++)
        {
            await RecordStopsAsync(scope, cancellationToken).ConfigureAwait(false);
            ModelResponse response;
            try
            {
                response = await AskAsync(scope, calls, number, cancellationToken).ConfigureAwait(false);
            }
            catch (ProviderException overflow) when (overflow.Class == ErrorClass.Capacity && !_capacityTried && _lastCompiled is { } overflowed)
            {
                // The context overflowed the provider (plan revision 48, C4, R5; audit 2026-12-02, V5): the overflow is journaled
                // and the request opened again, one compaction is tried, and when one is activated the same request is compiled
                // again and sent once more. A second overflow in the turn, or no compaction, ends the turn with the provider's code.
                _capacityTried = true;
                if (Record.ActiveGoal?.Ledger.HeldFor(scope.TurnId) is { } held)
                {
                    await _journal.AppendAsync(BudgetBatches.Closing(Record, new BudgetUnresolved(held))).ConfigureAwait(false);
                }

                await _journal.AppendAsync(new TurnRetryScheduled(scope.TurnId, number, 2, 0, ErrorClass.Capacity, overflow.Code.Value)).ConfigureAwait(false);
                if (!await CompactAsync(scope, overflowed, number, cancellationToken).ConfigureAwait(false))
                {
                    throw;
                }

                number--;
                continue;
            }

            if (response.Stop == StopReason.ToolUse && !response.ToolCalls.Any())
            {
                throw new ProviderException(ErrorCodes.ProviderResponseMalformed, "The model's response stopped for a tool call and has none.");
            }

            // Complete calls run whatever the answer stopped for, but a refusal; a call cut off at the output limit never runs (K8, G5).
            ToolCallBlock? cut = AnswerCalls.CutOff(response);
            cutOffs = cut is null ? 0 : cutOffs + 1;
            _answers!.OutputLimit = _lastCompiled?.Request.MaxOutputTokens;
            await _answers.RunAsync(scope, calls, _executor!, response, number, cut, cancellationToken).ConfigureAwait(false);

            if (cancellationToken.IsCancellationRequested)
            {
                return TurnOutcome.Cancelled;
            }

            TurnOutcome? ended = AnswerCalls.After(response, cutOffs);
            // A pending update may keep a normal final answer open. It cannot override a refusal,
            // an exhausted request limit, an approval or a goal waiting for its owner's decision.
            if (ended is null or TurnOutcome.EndTurn && response.Stop != StopReason.PauseTurn && cut is null
                && number < RequestCap.For(_options, Record) && number < int.MaxValue - 1 && !_executor!.BlockedOnApproval
                && await Steering.RecordAsync(_history, scope.TurnId, number, Record.ActiveGoal, _ports.Time, cancellationToken).ConfigureAwait(false))
            {
                continue;
            }

            if (ended is { } outcome && !ContinueEmptyReply(response, goalTurn, number))
            {
                return outcome;
            }
        }

        return TurnOutcome.RequestLimit;
    }

    /// <summary>
    /// A local stream can finish after thinking without delivering an answer. Keep the recorded response and usage.
    /// Continue once through the budgeted request loop, never replay a call or resume after a possible side effect.
    /// GoalDriver owns all goal continuations and counts idle turns against its own limit.
    /// </summary>
    private bool ContinueEmptyReply(ModelResponse response, bool goalTurn, int number)
    {
        if (goalTurn || !response.EmptyEnd || Pictures.Tool is not null || _executor!.BlockedOnApproval
            || _options.Provider is not { Local: true, BaseUrl.IsLoopback: true, Protocol: Domain.Providers.ProviderProtocol.OpenAiCompat })
        {
            return false;
        }

        // An entirely empty stream before any work gives us no evidence of an interrupted answer.
        if (_emptyFollowUp != 0 || !_answers!.InspectionOnly
            || (!_answers.RanCalls && !response.Message.Blocks.OfType<ThinkingBlock>().Any(static block => !string.IsNullOrWhiteSpace(block.Text))))
        {
            throw new ProviderException(ErrorCodes.ProviderResponseMalformed,
                "The local model stopped without a visible reply. Review any tool results before continuing.");
        }

        _emptyFollowUp = number + 1;
        return true;
    }

    /// <summary>The owner's stops of background jobs that wait to be recorded, recorded before the model is asked again (plan revision 95, C39).</summary>
    private Task RecordStopsAsync(ExecutionScope scope, CancellationToken cancellationToken) =>
        _stops is { IsEmpty: false } stops && _executor is { } executor ? stops.RecordAsync(scope, executor, cancellationToken) : Task.CompletedTask;

    /// <summary>
    /// One model request: compiled, journaled with what the compiler reduced as about to leave, sent, and its
    /// response stored and journaled.
    /// </summary>
    private async Task<ModelResponse> AskAsync(ExecutionScope scope, ToolCallRunner calls, int number, CancellationToken cancellationToken)
    {
        // A goal that stalled, or whose time is up, asks the model nothing more (plan revision 47, R1, R4).
        if (await BudgetGate.StalledAsync(_journal, _ports.Time).ConfigureAwait(false) is { } stalled)
        {
            throw BudgetGate.Stalled(stalled);
        }

        // The owner's spend limits hold back a request that would start beyond them, before anything of it is compiled or sent.
        await UsageMeter.CheckAsync(_ports, _options, Record.SessionId, cancellationToken).ConfigureAwait(false);
        CompiledContext compiled = await CompileAsync(scope, calls, number, cancellationToken).ConfigureAwait(false);

        // Every byte of the request is in the blob store before the journal names it and before it is sent (CV-8).
        await Task.WhenAll(compiled.Pending.Blobs.Select(content => ReceiptStore.StoreAsync(_ports.Blobs, content))).ConfigureAwait(false);
        compiled.Pending.MarkStored();

        // Compilation may have incurred charges. Hold the allowance through the response's journal batch.
        using var allowance = new RequestAllowance(_ports, _options, Record.SessionId);
        await allowance.EnterAsync(cancellationToken).ConfigureAwait(false);

        // One batch: what the compiler changed, the compiled request, its reservation under a goal, and that it is about
        // to leave (§7.12.2; plan revision 47, B2). A request the goal cannot pay for is not sent (R5): the goal pauses at its limit (row D-P8-115).
        BudgetReserved? reserved = await BudgetGate.RequestOrPauseAsync(_journal, _ports, scope.TurnId, compiled.Compiled.Stats.EstimatedTokens, compiled.Request.MaxOutputTokens).ConfigureAwait(false);
        await _journal.AppendAsync([.. compiled.Events, .. reserved is null ? Array.Empty<EventPayload>() : [reserved], new TurnModelRequested(scope.TurnId, number, compiled.Digest)]).ConfigureAwait(false);
        _assembler.MarkSent();
        _observer?.OnContextCompiled(Record.SessionId, compiled.Compiled, compiled.Events.OfType<ContextRebased>().FirstOrDefault());

        DateTimeOffset started = _ports.Time.GetUtcNow();
        ModelRequest request = number == 1 && Pictures.Tool is { } images && Record.ActiveGoal is null
            ? compiled.Request.WithImages(images) : compiled.Request;
        (BlobReference stored, ModelResponse response) = await _exchange.SendAsync(scope.TurnId, number, request, () => _requests = number, allowance, cancellationToken).ConfigureAwait(false);

        // A write's or edit's precondition the model left out is the session's own last state of the file, put into the call before it is recorded (D-P8-104).
        response = await _states.FillAsync(response, Record, scope.Ports, cancellationToken).ConfigureAwait(false);

        // The answer is worded here, once, and recorded in the batch that records its response: after a
        // restart it is read back, and the events are never put together again (CV-8).
        _assembler.AddAnswer(scope.TurnId, response.Message, response.OutputTokens);
        try
        {
            // The answer with the pair of what was estimated and what the provider counted (V13), and the digest of the body that left (V15).
            var responded = new TurnModelResponded(scope.TurnId, number, stored.Digest, stored.Size, response.InputTokens, response.OutputTokens, response.Stop, response.CachedInputRecorded, compiled.Compiled.Stats.EstimatedTokens, response.RequestBody);
            EventPayload[] facts = UsageMeter.Facts(responded, response, _options, started, _ports.Time);
            await _history.RecordAsync(scope.TurnId, facts).ConfigureAwait(false);
            UsageMeter.Tell(_observer, Record.SessionId, facts);
        }
        catch
        {
            _assembler.DropLast();
            throw;
        }

        _text = string.Concat(response.Message.Blocks.OfType<TextBlock>().Select(static block => block.Text));
        return response;
    }

    /// <summary>
    /// The request's compile: the memory and the files read checked again, the episodes for the first request, and
    /// one summarising compaction when R1 to R6 leave it over its target (plan revision 48, C4).
    /// </summary>
    private async Task<CompiledContext> CompileAsync(ExecutionScope scope, ToolCallRunner calls, int number, CancellationToken cancellationToken)
    {
        // A plan accepted within this turn shows the model the tools of its work from this request on (2026-12-11), not from the next turn,
        // which for a plan-first goal comes only once the whole plan is worked.
        if (ShownTools.AfterAcceptance(_assembler.Hidden, Record, _options) is { } working)
        {
            _assembler.Show(working);
            scope.Hidden = working;
        }

        ContextHead? requestHead = number == 1 ? _imageHead : null;
        scope.Hidden = requestHead?.Hidden ?? _assembler.Hidden;

        // The memory shown at this request and the files read so far, checked again in one contained read-only
        // operation before the request is compiled (revision 38, S3, S6, R9).
        Memory.MemoryShown shown = await _memory.ShownAsync(_ports, Record.WorkspaceId, _options, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<(string Path, string Sha256)> read = await _inspection.FilesAsync(_ports, Record, cancellationToken).ConfigureAwait(false);
        (string Path, string Sha256)[] named = [.. Memory.MemoryInjection.Files(shown).Concat(read).DistinctBy(static file => file.Path, StringComparer.Ordinal).Take(KernelTools.MaxDigestPaths)];
        IReadOnlyDictionary<string, string?>? found = named.Length == 0
            ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : await calls.FreshnessAsync(number, named, CancellationToken.None).ConfigureAwait(false);
        Memory.MemoryLines memory = Memory.MemoryInjection.Lines(shown, found);
        IReadOnlyList<string> inspection = InspectionTable.Lines(read, found);
        await _notes.RefreshAsync(Record, _ports.Blobs, cancellationToken).ConfigureAwait(false);
        if (number == 1)
        {
            // The episodes that best match the user's message, their files checked once, for every request of the turn (revision 38, R7).
            IReadOnlyList<Domain.Ports.ClosedEpisode> corpus = await _ports.Reader.ListClosedEpisodesAsync(Record.WorkspaceId, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<(Episodes.EpisodeText Text, int Matched)> best = Episodes.EpisodeRanking.Best(_prompt, corpus);
            IReadOnlyDictionary<string, string?>? health = best.Count == 0 ? null : await calls.HealthAsync("episodes", _prompt, CancellationToken.None).ConfigureAwait(false);
            _episodes = Episodes.EpisodePointers.Lines(Episodes.EpisodeRanking.Rank(best, health, Episodes.EpisodePointers.Most));
            await CalibrationSeed.SeedAsync(_journal, _ports, _options, scope.TurnId, _prompt, cancellationToken).ConfigureAwait(false);
        }

        // Under the rewrite scheduler (context pass 2B): append only within a turn, a rewrite at a prompt boundary or on a cold cache, the
        // guard when the next request would not fit, and a summary only as the last resort.
        CompiledContext compiled = await ScheduledCompile.RunAsync(
            number,
            _ports.Time.GetUtcNow(),
            Record,
            _options,
            plan => ExactCount.WithAsync(_assembler.Compile(Tail(scope, memory, inspection, number), _options.MaxOutputTokens, _options.Effort, scope.TurnId, number, plan, requestHead), _ports.Tokens, _options.Provider, cancellationToken),
            overflowing => CompactAsync(scope, overflowing, number, cancellationToken)).ConfigureAwait(false);

        // Nothing leaves that does not fit the model's window (V4).
        _lastCompiled = RequestGate.Fits(compiled) ? compiled : throw RequestGate.TooLarge(compiled);
        return compiled;
    }

    /// <summary>One summarising compaction for <paramref name="compiled"/>, the request it would shorten (plan revision 48, C4); true when one was activated.</summary>
    private Task<bool> CompactAsync(ExecutionScope scope, CompiledContext compiled, int number, CancellationToken cancellationToken) =>
        _executor is { } executor
            ? new Context.Compaction.Compactor(scope, executor, _assembler, number, _observer).TryAsync(compiled, cancellationToken)
            : Task.FromResult(false);

    /// <summary>The request-local tail: what may differ from one request to the next stands here and nowhere else.</summary>
    private ContextTail Tail(ExecutionScope scope, Memory.MemoryLines memory, IReadOnlyList<string> inspection, int number) => new(
        scope.Mode,
        Record.Tainted,
        [.. Record.Operations
            .Where(static operation => operation is { State: OperationState.Interrupted or OperationState.Cancelled, Effect: EffectCertainty.Unknown })
            .OrderBy(static operation => operation.Id.Value)
            .Select(static operation => $"{operation.Kind} ({operation.Id}) - it is not known whether it took effect")],
        TailProjections.Focus(Record.Cognition.Focus),
        TailProjections.Todos(Record.Cognition, number),
        memory.Workspace,
        _episodes,
        inspection,
        TailProjections.Goal(Record.ActiveGoal, Record.Shelf),
        TailProjections.ActiveEntries(Record.Cognition),
        TailProjections.Leases(Record.Shelf),
        [.. TailProjections.SuspendedChildren(Record.Subagents), .. _answers?.Ultra?.Lines() ?? []],
        number == _emptyFollowUp
            ? [.. _notes.Checkpoint, "Your last response ended without a visible reply. Continue from the results already here. Do not repeat actions. Give a visible answer or the next permitted tool call."]
            : _notes.Checkpoint,
        _notes.Plan,
        TailProjections.Budget(Record.ActiveGoal, Record.ActiveGoal is { } goal ? BudgetGate.Elapsed(goal, _ports.Time) : 0))
    { Skills = Skills.SkillSection.Lines(_options.Skills, Record.Context.Skills.Names, Record.Context.Skills.Suggested), Owner = memory.Owner };
}
