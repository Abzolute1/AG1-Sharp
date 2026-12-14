using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.StateMachines;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Subagents;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Ultra;

/// <summary>
/// One turn run as an Ultra orchestration (parallel subagents of 2026-12-03), held to its structure by the Kernel rather than asked of
/// the model. Step 1, scout: only explore subagents run, several at once, to map the task. Step 2, plan and build: the parent gives each
/// independent work item to its own implement subagent in one answer, each with the claims of the files it will change, and changes
/// nothing itself; the builders run in parallel within the agents limit. Then, before the parent is asked again, the Kernel checks each
/// finished item with a fresh checker and sends a failed one back to a new builder (<see cref="UltraChecks"/>). Step 3, integrate: the
/// parent may use every tool, is shown where each item stands, and reports what was verified and what was not. The parent learns the
/// step from one short section of the tail, which an ordinary turn never has; the person follows it through <see cref="UltraNotice"/>.
/// </summary>
internal sealed class UltraTurn : ICallGate
{
    private readonly ExecutionScope _scope;
    private readonly ISessionObserver? _observer;
    private readonly int _limit;
    private readonly List<UltraItem> _items = [];
    private readonly Dictionary<string, UltraItem> _byCall = new(StringComparer.Ordinal);
    private string _step = UltraPhases.Scout;
    private int _scouts;

    public UltraTurn(ExecutionScope scope, ISessionObserver? observer, int limit)
    {
        _scope = scope;
        _observer = observer;
        _limit = limit;

        // Before anything runs, the person is told roughly how many agents the turn will use.
        Say(UltraPhases.Scout, $"Ultra: this turn works with about {Estimate()} agents, at most {_limit} at a time. First, scouts map the task.");
    }

    /// <summary>The items of the plan so far, in order.</summary>
    public IReadOnlyList<UltraItem> Items => _items;

    /// <inheritdoc/>
    public ToolException? Refusal(ToolCallBlock call, PreparedToolCall prepared)
    {
        if (string.Equals(prepared.Entry.Name, Skills.SkillReads.ReadTool, StringComparison.Ordinal) && Skills.SkillOrder.Of(call.Arguments) is not null)
        {
            // The tail tells the model to read a skill that applies before it starts (skills of 2026-12-10): that read is taken in
            // every step, scouting included; it changes nothing and runs nothing in the workspace (2026-12-11).
            return null;
        }

        bool task = string.Equals(prepared.Entry.Name, KernelTools.Task, StringComparison.Ordinal);
        TaskCall? asked = task ? TaskCall.Read(call.Arguments) : null;
        if (string.Equals(_step, UltraPhases.Scout, StringComparison.Ordinal))
        {
            return asked is { Profile: SubagentProfile.Explore }
                ? null
                : Refuse("This is the scouting step of an Ultra turn: only explore subagents run now. Call task with profile explore, several times in one answer, each mapping one part of the task.");
        }

        if (asked is { Profile: SubagentProfile.Implement, Claims: null, ResumeFrom: null })
        {
            return Refuse("In an Ultra turn each work item names the files it will change: call task again with claims.");
        }

        return !task && string.Equals(_step, UltraPhases.Build, StringComparison.Ordinal) && (prepared.Entry.MutatesWorkspace || prepared.Entry.Effect == ToolEffect.Execute)
            ? Refuse("In this step of an Ultra turn the builders make the changes: give this work to an implement subagent with its claims, in one answer with the other work items.")
            : null;
    }

    /// <inheritdoc/>
    public ChildOrder? OrderFor(ToolCallBlock call) =>
        _byCall.TryGetValue(call.Id, out UltraItem? item) ? new ChildOrder(SubagentRoles.Build, item.Number)
        : TaskCall.Read(call.Arguments).Profile == SubagentProfile.Explore ? new ChildOrder(SubagentRoles.Scout)
        : new ChildOrder(SubagentRoles.Build);

    /// <summary>
    /// Before the calls of an answer run, keyed as their operations are: each implement <c>task</c> the current step takes becomes the
    /// plan's next work item, numbered in the order the parent gave them.
    /// </summary>
    public void Before(IReadOnlyList<ToolCallBlock> calls)
    {
        int planned = _items.Count;
        foreach (ToolCallBlock call in calls.Where(static call => string.Equals(call.Name, KernelTools.Task, StringComparison.Ordinal)))
        {
            if (!_scope.Ports.Catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _) || Refusal(call, prepared) is not null)
            {
                continue;
            }

            if (TaskCall.Read(call.Arguments) is { Profile: SubagentProfile.Implement, Claims: { } claims } asked)
            {
                var item = new UltraItem(_items.Count + 1, asked.Prompt, claims, ActionDigests.ComputeIdempotencyKey(_scope.Record.SessionId, _scope.TurnId, call.Id, ActionDigests.ComputeArgsDigest(prepared.Entry.Name, prepared.ArgsCanonical.Span)));
                _items.Add(item);
                _byCall[call.Id] = item;
            }
        }

        if (_items.Count > planned)
        {
            int count = _items.Count - planned;
            Say(UltraPhases.Build, string.Create(CultureInfo.InvariantCulture, $"Plan: {count} work {(count == 1 ? "item" : "items")}, built {Math.Min(count, _limit)} at a time. About {Estimate()} agents in all."));
        }
    }

    /// <summary>
    /// After the calls of an answer ran: the scouting step ends once a scout has run, and every item built in it is checked, and rebuilt
    /// when its check fails, before the parent is asked again.
    /// </summary>
    public async Task AfterAsync(OperationExecutor executor, IReadOnlyList<ToolCallBlock> calls, CancellationToken cancellationToken)
    {
        int scouted = calls.Count(call => string.Equals(call.Name, KernelTools.Task, StringComparison.Ordinal) && !_byCall.ContainsKey(call.Id) && Ran(call));
        _scouts += scouted;
        if (string.Equals(_step, UltraPhases.Scout, StringComparison.Ordinal) && scouted > 0)
        {
            _step = UltraPhases.Build;
            Say(UltraPhases.Plan, string.Create(CultureInfo.InvariantCulture, $"{scouted} {(scouted == 1 ? "scout has" : "scouts have")} reported. Next, the plan: work items and the files each will change."));
        }

        UltraItem[] built = [.. calls.Select(call => _byCall.GetValueOrDefault(call.Id)).OfType<UltraItem>()];
        if (built.Length == 0)
        {
            return;
        }

        await new UltraChecks(_scope, executor, (item, phase, text) => Say(phase, text, item.Number)).RunAsync(built, cancellationToken).ConfigureAwait(false);
        _step = UltraPhases.Integrate;
        int verified = _items.Count(static item => item.State == UltraItemState.Verified);
        Say(UltraPhases.Integrate, string.Create(CultureInfo.InvariantCulture, $"{verified} of {_items.Count} work {(_items.Count == 1 ? "item" : "items")} verified. The work is being put together."));
    }

    /// <summary>The lines of the tail's <c>&lt;subagents&gt;</c> section that tell the parent the step it is in.</summary>
    public IReadOnlyList<string> Lines()
    {
        string limit = _limit.ToString(CultureInfo.InvariantCulture);
        if (string.Equals(_step, UltraPhases.Scout, StringComparison.Ordinal))
        {
            return [$"ultra step 1 of 3, scout: map the task with several explore subagents in one answer (task, profile explore); at most {limit} run at once. Nothing else runs in this step."];
        }

        if (string.Equals(_step, UltraPhases.Build, StringComparison.Ordinal))
        {
            return [$"ultra step 2 of 3, plan and build: give each independent work item to its own implement subagent in one answer, with claims naming the files it will change; at most {limit} run at once, and each finished item is then checked by a fresh subagent. You change no file yourself in this step."];
        }

        return
        [
            "ultra step 3 of 3, integrate: put the work together; you may use every tool. Then tell the user plainly which work items were verified and which were not.",
            .. _items.Select(static item => TailProjections.OneLine(Cut(item.Line()))),
        ];
    }

    /// <summary>About how many subagents the turn uses: its scouts, and a builder and a checker for each item, or for a step's worth while there is no plan.</summary>
    private int Estimate() => (_scouts > 0 ? _scouts : Math.Min(_limit, 3)) + (2 * (_items.Count > 0 ? _items.Count : _limit)) + _items.Sum(static item => 2 * (item.Attempts - 1));

    private bool Ran(ToolCallBlock call) =>
        _scope.Ports.Catalog.TryPrepare(call.Name, call.Arguments, out PreparedToolCall? prepared, out _)
        && _scope.Record.FindByKey(ActionDigests.ComputeIdempotencyKey(_scope.Record.SessionId, _scope.TurnId, call.Id, ActionDigests.ComputeArgsDigest(prepared.Entry.Name, prepared.ArgsCanonical.Span))) is { } operation
        && string.Equals(operation.Kind, KernelTools.Task, StringComparison.Ordinal)
        && operation.State is OperationState.Succeeded or OperationState.Failed;

    private void Say(string phase, string text, int? item = null) =>
        _observer?.OnUltra(_scope.Record.SessionId, _scope.TurnId, new UltraNotice(phase, text, Estimate(), _limit, item, _items.Count(static one => one.State == UltraItemState.Verified), _items.Count));

    private static ToolException Refuse(string why) => new(ErrorCodes.SubagentClaimRefused, why);

    private static string Cut(string line) => line.Length <= 400 ? line : line[..399] + "…";
}
