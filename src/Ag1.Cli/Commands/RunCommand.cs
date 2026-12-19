using System.CommandLine;
using Ag1.Cli.Approvals;
using Ag1.Cli.Hosting;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Policy;

namespace Ag1.Cli.Commands;

/// <summary>
/// <c>ag1s run [--workspace &lt;dir&gt;] [--prompt &lt;text&gt; | --prompt-file &lt;f&gt;] [--mode …] [--detach]</c>: one session in a
/// workspace, the current folder when none is named (audit 2026-12-02, P12). With a prompt it runs one turn; without one it reads
/// prompts from the console until an empty line. With <c>--detach</c> it returns once the turn has started, and the turn runs on
/// in the Host (P7). Offline only: <c>--transcript</c> replays a recorded model and <c>--approve-script</c> answers approvals from a file.
/// </summary>
internal static class RunCommand
{
    private static readonly string[] Modes = [.. SessionModes.Names];

    public static Command Create(CliContext context)
    {
        var workspace = new Option<string?>("--workspace") { Description = "The folder to work in; the current folder when left out. You are asked to grant it the first time." };
        var prompt = new Option<string?>("--prompt") { Description = "The prompt of a single turn." };
        var promptFile = new Option<string?>("--prompt-file") { Description = "A file that holds the prompt of a single turn." };
        var mode = new Option<string?>("--mode", "--access") { Description = "The access level of this run's session only: standard, full-access or locked-down. One looser than the default is asked about first." };
        var transcript = new Option<string?>("--transcript") { Description = "Offline: replay this transcript as the model." };
        var approveScript = new Option<string?>("--approve-script") { Description = "Offline: answer approvals from this file, one 'approve' or 'deny' per line." };
        var goal = new Option<string?>("--goal") { Description = "Start a goal in the first turn. Sessions waiting on your review, plan decision or resumption stay open." };
        var goalFile = new Option<string?>("--goal-file") { Description = "Start a goal whose objective is this file's text, for one longer than a command line takes." };
        var criterion = new Option<string[]>("--criterion") { Description = "An acceptance criterion of the goal; give it once for each.", AllowMultipleArgumentsPerToken = false };
        var requirement = new Option<string[]>("--requirement") { Description = "A non-negotiable requirement in id=verifier:text form; completion needs a fresh passing receipt from that pinned verifier. Give it once for each.", AllowMultipleArgumentsPerToken = false };
        var planFirst = new Option<bool>("--plan-first") { Description = "Plan the goal first: nothing can change the workspace until you accept a plan." };
        var byRule = new Option<bool>("--accept-plan-by-rule") { Description = "With --plan-first: accept the plan once it passes the harness's checks, without asking you; it is recorded as accepted by rule. For runs nobody watches." };
        var noPlanOffer = new Option<bool>("--no-plan-offer") { Description = "Start a large goal as given, without first offering to plan it: for scripts and runs nobody watches. Nothing is recorded as declined." };
        var spec = new Option<string[]>("--spec") { Description = "A file of the workspace that is the goal's specification; a plan-first goal reads it whole before its plan is submitted, and its steps cite its lines. Give it once for each.", AllowMultipleArgumentsPerToken = false };
        var allowTestChanges = new Option<bool>("--allow-test-changes") { Description = "Let the goal change the files its verifiers protect, such as tests." };
        var rigorous = new Option<bool>("--rigorous") { Description = "Complete the goal only once its tests are shown to notice small changes of the code it tests (a strength check; Node projects) and an independent review of its work finds nothing that stands. Slower: the tests run many times, and a reviewer reads the work." };
        var noLimit = new Option<bool>("--no-limit") { Description = "Give the goal no limit on tokens, time, tool calls or requests; it runs until it is done, paused or cancelled. The default is Standard for paid models and Overnight for local or unpriced models (16 hours, 20 million tokens, 5,000 tool calls, 3,000 requests)." };
        var ultra = new Option<bool>("--ultra") { Description = "Run each turn as Ultra: scouts map the task, several agents build it at once, and a fresh agent checks each part. Cloud models only." };
        var agents = new Option<int?>("--agents") { Description = "How many agents may work at the same time in this session, 1 to 16. The default is the one set for new sessions." };
        var detach = new Option<bool>("--detach") { Description = "Return as soon as the turn has started; it keeps running in the Host. 'ag1s session stop' stops it." };
        mode.AcceptOnlyFromAmong(Modes);
        var command = new Command("run", "Work in a folder: one turn for a prompt, or a chat at the console.");
        command.Options.Add(workspace);
        command.Options.Add(prompt);
        command.Options.Add(promptFile);
        command.Options.Add(mode);
        command.Options.Add(goal);
        command.Options.Add(goalFile);
        command.Options.Add(criterion);
        command.Options.Add(requirement);
        command.Options.Add(planFirst);
        command.Options.Add(noPlanOffer);
        command.Options.Add(byRule);
        command.Options.Add(spec);
        command.Options.Add(allowTestChanges);
        command.Options.Add(rigorous);
        command.Options.Add(noLimit);
        command.Options.Add(ultra);
        command.Options.Add(agents);
        command.Options.Add(detach);
        if (context.Offline)
        {
            command.Options.Add(transcript);
            command.Options.Add(approveScript);
        }

        command.SetAction((parsed, cancellationToken) => RunAsync(
            context,
            new RunRequest(parsed.GetValue(workspace) ?? context.CurrentFolder, parsed.GetValue(prompt), parsed.GetValue(promptFile), parsed.GetValue(mode), parsed.GetValue(transcript), parsed.GetValue(approveScript))
            {
                Goal = parsed.GetValue(goal),
                GoalFile = parsed.GetValue(goalFile),
                Criteria = parsed.GetValue(criterion) ?? [],
                Requirements = parsed.GetValue(requirement) ?? [],
                PlanFirst = parsed.GetValue(planFirst),
                PlanByRule = parsed.GetValue(byRule),
                NoPlanOffer = parsed.GetValue(noPlanOffer),
                Specs = parsed.GetValue(spec) ?? [],
                AllowTestChanges = parsed.GetValue(allowTestChanges),
                Rigorous = parsed.GetValue(rigorous),
                NoLimit = parsed.GetValue(noLimit),
                Ultra = parsed.GetValue(ultra),
                Agents = parsed.GetValue(agents),
                Detach = parsed.GetValue(detach),
            },
            cancellationToken));
        return command;
    }

    public static async Task<int> RunAsync(CliContext context, RunRequest request, CancellationToken cancellationToken)
    {
        if (request.Prompt is not null && request.PromptFile is not null)
        {
            context.Terminal.WriteError("ag1s: give --prompt or --prompt-file, not both.");
            return ExitCodes.Usage;
        }

        if (request.Goal is not null && request.GoalFile is not null)
        {
            context.Terminal.WriteError("ag1s: give --goal or --goal-file, not both.");
            return ExitCodes.Usage;
        }

        if (request.GoalFile is { } goalFile)
        {
            try
            {
                request = request with { Goal = await File.ReadAllTextAsync(goalFile, cancellationToken).ConfigureAwait(false) };
            }
            catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException)
            {
                context.Terminal.WriteError($"ag1s: {unreadable.Message} Check the file's name and that you can open it.");
                return ExitCodes.Usage;
            }
        }

        if (request.Goal is null && (request.Criteria.Count > 0 || request.Requirements.Count > 0 || request.Specs.Count > 0 || request.PlanFirst || request.NoPlanOffer || request.AllowTestChanges || request.NoLimit || request.Rigorous))
        {
            context.Terminal.WriteError("ag1s: --criterion, --requirement, --spec, --plan-first, --no-plan-offer, --allow-test-changes, --rigorous and --no-limit belong to a goal; give --goal too.");
            return ExitCodes.Usage;
        }

        if (request.PlanByRule && !request.PlanFirst)
        {
            context.Terminal.WriteError("ag1s: --accept-plan-by-rule accepts a plan, so it needs --plan-first.");
            return ExitCodes.Usage;
        }

        if (!TryRequirements(request.Requirements, out _, out string? requirementProblem))
        {
            context.Terminal.WriteError("ag1s: " + requirementProblem);
            return ExitCodes.Usage;
        }

        if (request.Detach && request.Prompt is null && request.PromptFile is null && request.Goal is null)
        {
            context.Terminal.WriteError("ag1s: --detach needs something to run on its own: give --prompt, --prompt-file or --goal.");
            return ExitCodes.Usage;
        }

        string? prompt;
        string? transcript;
        ApprovalScript? script;
        try
        {
            prompt = request.PromptFile is null ? request.Prompt : await File.ReadAllTextAsync(request.PromptFile, cancellationToken).ConfigureAwait(false);
            transcript = request.Transcript is null ? null : await File.ReadAllTextAsync(request.Transcript, cancellationToken).ConfigureAwait(false);
            script = request.ApproveScript is null ? null : ApprovalScript.Parse(await File.ReadAllTextAsync(request.ApproveScript, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception unreadable) when (unreadable is IOException or UnauthorizedAccessException or FormatException)
        {
            context.Terminal.WriteError($"ag1s: {unreadable.Message} Check the file's name and that you can open it.");
            return ExitCodes.Usage;
        }

        return await Admin.WithHostAsync(context, start: true, link => WorkAsync(context, link, request, prompt, transcript, script, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> WorkAsync(CliContext context, HostLink link, RunRequest request, string? prompt, string? transcript, ApprovalScript? script, CancellationToken cancellationToken)
    {
        if (await Admin.FindWorkspaceAsync(context, link, request.Workspace, offerGrant: true, script, cancellationToken).ConfigureAwait(false) is not { } workspace)
        {
            return ExitCodes.Failure;
        }

        // The mode is the run's session's own (revision 19, B-P3-07): the policy's stays as it is, and a looser one
        // is the Host's question.
        PolicyBody policy = await link.CallAsync<EmptyBody, PolicyBody>(UiMethods.PolicyGet, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        SessionInfoBody session = await ControlCall.RunAsync<SessionCreateBody, SessionInfoBody>(
            context, link, UiMethods.SessionCreate, new SessionCreateBody(workspace.WorkspaceId, transcript, request.Mode), script, cancellationToken, alwaysAsks: false).ConfigureAwait(false);
        await link.CallAsync<SubscribeBody, SubscribedBody>(UiMethods.EventsSubscribe, new SubscribeBody(0), cancellationToken).ConfigureAwait(false);
        bool chat = prompt is null && request.Goal is null && !request.Detach;
        string what = request.Detach ? "starting a turn in" : chat ? "chatting in" : "working in";
        context.Terminal.WriteError($"AG1 Sharp {context.BuildId}  ·  {what} {workspace.RootPath}  ·  {session.Mode ?? Admin.ModeName(policy.Mode)} mode{(link.IsOwner ? string.Empty : "  ·  no approvals from this terminal")}{(chat ? "  ·  an empty line ends the chat" : string.Empty)}");
        if (session.Instructions is { } instructions)
        {
            // The project's standing instructions the session's turns give the model (2026-12-10), under the line above.
            context.Terminal.WriteError(InstructionsWords.Line(instructions));
        }

        var turns = new TurnSession(context, link, session.SessionId, script);
        if (request.Detach)
        {
            // The session stays open: its turn runs on in the Host after this command has ended (P7).
            Task<TurnResultBody> started = request.Goal is { } detachedGoal
                ? link.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, GoalOf(session, request, detachedGoal), cancellationToken)
                : link.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session.SessionId, prompt!), cancellationToken);
            return await DetachedTurn.WaitForStartAsync(context, link, session.SessionId, started, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            if ((request.Ultra || request.Agents is not null) && !await SettingsAsync(context, link, session.SessionId, request, cancellationToken).ConfigureAwait(false))
            {
                return ExitCodes.Failure;
            }

            if (request.Goal is { } objective)
            {
                // The run's first turn starts the goal (plan revision 43, G2); a goal that did not start ends the run.
                int goalStarted = await GoalAsync(context, turns, GoalOf(session, request, objective), cancellationToken).ConfigureAwait(false);
                if (goalStarted != ExitCodes.Success)
                {
                    return goalStarted;
                }
            }

            return prompt is null
                ? await ConverseAsync(context, turns, cancellationToken).ConfigureAwait(false)
                : await TurnAsync(context, turns, prompt, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // Closing a session permanently rules out review and resumption. A foreground run
            // still stops its tools on exit and never silently detaches active work.
            if (request.Goal is null || !await WaitingAsync(context, link, session).ConfigureAwait(false))
            {
                await link.CallAsync<SessionRefBody, EmptyBody>(UiMethods.SessionClose, new SessionRefBody(session.SessionId), CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    private static async Task<bool> WaitingAsync(CliContext context, HostLink link, SessionInfoBody session)
    {
        var id = session.SessionId;
        GoalStatusBody status = await link.CallAsync<GoalReadBody, GoalStatusBody>(
            UiMethods.GoalRead, new GoalReadBody(id), CancellationToken.None).ConfigureAwait(false);
        string? next = status.Goal switch
        {
            { Phase: "reviewRequired" } => $"Review required. Read 'ag1s session read {id}' and choose 'ag1s goal review {id} accept' or 'ag1s goal review {id} return'.",
            { Phase: "planSubmitted" } => $"Plan awaiting approval. Run 'ag1s plan show {id}'.",
            { Phase: "stalled", StallReason: "budgetExhausted" } => $"Budget reached. Check 'ag1s goal resume --help' before resuming {id} with new limits.",
            { Phase: "stalled" } => $"Goal stopped. Check 'ag1s session read {id}' before running 'ag1s goal resume {id}'.",
            { Phase: "executing", TurnOpen: false } => $"Turn stopped. Run 'ag1s goal continue {id}' to continue.",
            _ => null,
        };
        if (next is null)
        {
            return false;
        }

        context.Terminal.WriteError($"Session {id} remains open. {next}");
        return true;
    }

    /// <summary>
    /// The run's session's agents limit and Ultra switch (parallel subagents of 2026-12-03), set before its first turn; false when the Host
    /// refused them, which is then said.
    /// </summary>
    private static async Task<bool> SettingsAsync(CliContext context, HostLink link, Ag1.Domain.Ids.SessionId session, RunRequest request, CancellationToken cancellationToken)
    {
        try
        {
            SessionSettingsBody set = await link.CallAsync<SessionSettingsSetBody, SessionSettingsBody>(AgentMethods.Set, new SessionSettingsSetBody(session, request.Agents, Ultra: request.Ultra ? true : null), cancellationToken).ConfigureAwait(false);
            context.Terminal.WriteError(set.Ultra == true ? $"Ultra is on: at most {set.Agents} agents work at the same time." : $"At most {set.Agents} agents work at the same time.");
            return true;
        }
        catch (HostCallException refused)
        {
            context.Terminal.WriteError($"ag1s: {refused.Message}");
            return false;
        }
    }

    private static GoalStartBody GoalOf(SessionInfoBody session, RunRequest request, string objective)
    {
        _ = TryRequirements(request.Requirements, out GoalRequirementBody[] requirements, out _);
        return new GoalStartBody(
            session.SessionId,
            objective,
            request.Criteria,
            request.PlanFirst ? GoalModes.PlanFirst : GoalModes.Direct,
            request.AllowTestChanges,
            request.NoLimit ? new GoalBudgetBody() : null,
            requirements,
            request.Rigorous ? true : null,
            request.Specs.Count == 0 ? null : request.Specs,
            request.PlanByRule ? true : null,
            request.NoPlanOffer ? true : null);
    }

    /// <summary>Parses the CLI's compact requirement syntax without silently treating ordinary prose as a proof contract.</summary>
    private static bool TryRequirements(IReadOnlyList<string> raw, out GoalRequirementBody[] requirements, out string? problem)
    {
        var parsed = new List<GoalRequirementBody>();
        foreach (string one in raw)
        {
            int equals = one.IndexOf('=');
            int colon = equals < 0 ? -1 : one.IndexOf(':', equals + 1);
            if (equals <= 0 || colon <= equals + 1 || colon == one.Length - 1)
            {
                requirements = [];
                problem = "each --requirement must use id=verifier:text, for example puzzles=dotnet.test:Use the checked puzzle corpus.";
                return false;
            }

            parsed.Add(new GoalRequirementBody(one[..equals].Trim(), one[(colon + 1)..].Trim(), one[(equals + 1)..colon].Trim()));
        }

        requirements = [.. parsed];
        problem = null;
        return true;
    }

    /// <summary>One turn. An interrupt (Ctrl+C) stops the turn; it then ends as cancelled.</summary>
    private static async Task<int> TurnAsync(CliContext context, TurnSession turns, string prompt, CancellationToken cancellationToken)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using IDisposable interrupt = context.Terminal.OnInterrupt(turn.Cancel);
        return ExitCodes.For(await turns.PromptAsync(prompt, turn.Token).ConfigureAwait(false));
    }

    /// <summary>The turn that starts a goal. An interrupt stops the turn, as for a prompt.</summary>
    private static async Task<int> GoalAsync(CliContext context, TurnSession turns, GoalStartBody start, CancellationToken cancellationToken)
    {
        using var turn = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using IDisposable interrupt = context.Terminal.OnInterrupt(turn.Cancel);
        TurnResultBody result = await turns.StartGoalAsync(start, turn.Token).ConfigureAwait(false);
        await SessionSend.WriteOfferAsync(context, turns.Link, start.SessionId, result.TurnId, cancellationToken).ConfigureAwait(false);
        return ExitCodes.For(result);
    }

    /// <summary>A chat: one turn for each line typed, until an empty line or the end of input.</summary>
    private static async Task<int> ConverseAsync(CliContext context, TurnSession turns, CancellationToken cancellationToken)
    {
        int exit = ExitCodes.Success;
        while (!cancellationToken.IsCancellationRequested)
        {
            context.Terminal.Write("\n› ");
            if (context.Terminal.ReadLine(cancellationToken) is not { } line || string.IsNullOrWhiteSpace(line))
            {
                break;
            }

            exit = await TurnAsync(context, turns, line, cancellationToken).ConfigureAwait(false);
        }

        return exit;
    }
}
