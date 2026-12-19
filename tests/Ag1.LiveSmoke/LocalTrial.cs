using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Host;
using Ag1.Security.Windows.Ipc;
using Ag1.Testing.Containment;

namespace Ag1.LiveSmoke;

/// <summary>
/// The supervised run against the owner's local llama.cpp server (2026-12-04, the first live campaign): a Host composed in this
/// process on a data folder of the run's own, with the built-in <c>local</c> profile (<c>http://127.0.0.1:8080</c>, attach only),
/// containers leased from the tests' fixed pool, the Host's recorder on, and one session that is sent each prompt of a file in
/// turn. Nothing here reaches a paid provider. The whole journal is written to <c>journal.jsonl</c> for scripts to summarise.
/// <code>
/// Ag1.LiveSmoke --local --data &lt;folder&gt; --workspace &lt;folder&gt; --prompts &lt;file&gt; --out &lt;folder&gt;
///               [--steer &lt;text&gt;] [--approve all|edits|none|hold] [--stop-after &lt;seconds&gt;] [--max-minutes &lt;n&gt;] [--access standard|full-access|locked-down]
/// </code>
/// Prompts are separated by a line of three hyphens. <c>--stop-after</c> stops the first turn after that many seconds. Of the questions
/// the Host asks, <c>all</c> approves every one; <c>edits</c> approves <c>edit</c> and <c>write</c> and denies the other operations;
/// <c>none</c> denies every operation; <c>hold</c> leaves operation questions unanswered. Before 2026-12-04's second campaign <c>none</c>
/// meant what <c>edits</c> means now: the product asked, and the rig approved.
/// </summary>
internal static class LocalTrial
{
    private static readonly string[] Valued = ["--data", "--workspace", "--prompts", "--out", "--approve", "--stop-after", "--max-minutes", "--access", "--fault", "--session", "--kill-after", "--max-output", "--context-window", "--base-url", "--model", "--goal-criteria", "--steer"];

    /// <summary>Runs the trial the arguments after <c>--local</c> describe; 0 when every turn ended, 1 otherwise, 64 for a wrong command line.</summary>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int index = 0; index < args.Count; index++)
        {
            if (!Valued.Contains(args[index], StringComparer.Ordinal) || index + 1 >= args.Count)
            {
                await Console.Error.WriteLineAsync("unknown or incomplete argument " + args[index]).ConfigureAwait(false);
                return 64;
            }

            values[args[index]] = args[++index];
        }

        if (!values.TryGetValue("--data", out string? data) || !values.TryGetValue("--workspace", out string? workspace) || !values.TryGetValue("--prompts", out string? promptFile) || !values.TryGetValue("--out", out string? output))
        {
            await Console.Error.WriteLineAsync("--data, --workspace, --prompts and --out are required").ConfigureAwait(false);
            return 64;
        }

        int window = Ag1.Domain.Providers.ProviderProfile.LocalDefault.ContextWindow;
        if (values.TryGetValue("--context-window", out string? requested)
            && (!int.TryParse(requested, NumberStyles.None, CultureInfo.InvariantCulture, out window)
                || window is < Ag1.Domain.Providers.ProviderProfile.MinContextWindow or > Ag1.Domain.Providers.ProviderProfile.MaxContextWindow))
        {
            await Console.Error.WriteLineAsync("Invalid --context-window.").ConfigureAwait(false);
            return 64;
        }

        int outputLimit = Math.Min(Ag1.Domain.Providers.ProviderProfile.LocalDefault.MaxOutputTokens, window / 4);
        if (values.TryGetValue("--max-output", out string? most)
            && (!int.TryParse(most, NumberStyles.None, CultureInfo.InvariantCulture, out outputLimit) || outputLimit < 1 || outputLimit >= window))
        {
            await Console.Error.WriteLineAsync("--max-output must be positive and smaller than the context window.").ConfigureAwait(false);
            return 64;
        }

        string[] prompts = [.. (await File.ReadAllTextAsync(promptFile, cancellationToken).ConfigureAwait(false)).ReplaceLineEndings("\n").Split("\n---\n").Select(static one => one.Trim()).Where(static one => one.Length > 0)];
        int stopAfter = values.TryGetValue("--stop-after", out string? stop) ? int.Parse(stop, CultureInfo.InvariantCulture) : 0;
        int minutes = values.TryGetValue("--max-minutes", out string? max) ? int.Parse(max, CultureInfo.InvariantCulture) : 60;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromMinutes(minutes));
        Directory.CreateDirectory(output);
        Directory.CreateDirectory(workspace);
        var trial = new Trial(Path.GetFullPath(data), Path.GetFullPath(workspace), Path.GetFullPath(output), prompts, string.Equals(values.GetValueOrDefault("--approve", "all"), "all", StringComparison.Ordinal), stopAfter, values.GetValueOrDefault("--access"))
        {
            Fault = values.GetValueOrDefault("--fault"),
            Resume = values.GetValueOrDefault("--session"),
            KillAfter = values.TryGetValue("--kill-after", out string? kill) ? int.Parse(kill, CultureInfo.InvariantCulture) : 0,
            Hold = string.Equals(values.GetValueOrDefault("--approve"), "hold", StringComparison.Ordinal),
            DenyAll = string.Equals(values.GetValueOrDefault("--approve"), "none", StringComparison.Ordinal),
            MaxOutput = outputLimit,
            ContextWindow = window,
            BaseUrl = values.GetValueOrDefault("--base-url"),
            Model = values.GetValueOrDefault("--model"),
            Steering = values.GetValueOrDefault("--steer"),
            GoalCriteria = values.TryGetValue("--goal-criteria", out string? criteria) ? [.. criteria.Split('|').Select(static one => one.Trim()).Where(static one => one.Length > 0)] : null,
        };
        return await trial.RunAsync(limit.Token).ConfigureAwait(false);
    }

    private sealed record Trial(string Data, string Workspace, string Output, string[] Prompts, bool ApproveAll, int StopAfter, string? Access)
    {
        public string? Fault { get; init; }

        public string? Resume { get; init; }

        public int KillAfter { get; init; }

        /// <summary>The output limit of the profile, to make an answer reach it soon; 0 for the built-in profile's own.</summary>
        public int MaxOutput { get; init; }

        public int ContextWindow { get; init; }

        /// <summary>The model server's address, for a server on another port than the built-in profile's; null for its own.</summary>
        public string? BaseUrl { get; init; }

        /// <summary>The model's name as the request sends it; null for the built-in profile's.</summary>
        public string? Model { get; init; }

        /// <summary>Optional test message to offer at the first activity of the first turn.</summary>
        public string? Steering { get; init; }

        /// <summary>
        /// The acceptance criteria of a goal, separated by <c>|</c> on the command line: with them the first prompt is a goal's objective,
        /// started with <c>goal.start</c>, which the Host continues by itself until the goal stops (D-P8-93); null for an ordinary prompt.
        /// </summary>
        public string[]? GoalCriteria { get; init; }

        /// <summary>Whether operation questions are left unanswered.</summary>
        public bool Hold { get; init; }

        /// <summary>Whether every operation question is denied, edits and writes included.</summary>
        public bool DenyAll { get; init; }

        public async Task<int> RunAsync(CancellationToken cancellationToken)
        {
            string contained = Path.Combine(AppContext.BaseDirectory, "probe");
            (string data, string pipe) = HostEnvironment.Locate(UserPipe.CurrentUserSid(), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Data);
            using PooledContainers containers = PooledContainers.Shared(static stem => Ag1.Security.Windows.ContainmentMaintenance.DeleteContainers(stem));
            var options = new HostOptions(data, pipe, AppContext.BaseDirectory, contained, Offline: false, "local-trial", Path.Combine(Output, "records"), Provider: "local")
            {
                Containers = containers,
                TraverseFloor = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Data)),
            };
            using ContainedAccess access = ContainedAccess.Grant(contained);
            await using HostRuntime runtime = await HostRuntime.StartAsync(options, new GateVerifier(), TimeProvider.System, composition: null, Providers(), cancellationToken).ConfigureAwait(false);
            await using GateClient client = await GateClient.ConnectAsync(pipe, new CryptoRandomSource(), cancellationToken).ConfigureAwait(false);
            client.ApproveAll = ApproveAll;
            client.Hold = Hold;
            client.DenyOperations = DenyAll;

            // The live events, as the desktop takes them, so that the running line's feed is counted.
            await client.CallAsync<SubscribeBody, SubscribedBody>(UiMethods.EventsSubscribe, new SubscribeBody(0), cancellationToken).ConfigureAwait(false);
            // A resumed session's Host already holds the grant the killed run made (the second campaign of 2026-12-04): it is used again.
            WorkspaceListBody listed = await client.CallAsync<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            WorkspaceInfoBody granted = listed.Workspaces.FirstOrDefault(one => string.Equals(Path.TrimEndingDirectorySeparator(one.RootPath), Path.TrimEndingDirectorySeparator(Workspace), StringComparison.OrdinalIgnoreCase))
                ?? await client.CallAsync<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, new WorkspaceGrantBody(Workspace), cancellationToken).ConfigureAwait(false);
            SessionId session = await SessionAsync(client, granted.WorkspaceId, cancellationToken).ConfigureAwait(false);

            // Said at once, so that a run killed mid-turn has left the id to resume.
            await Console.Out.WriteLineAsync(Invariant($"session {session} started")).ConfigureAwait(false);
            var report = new StringBuilder();
            report.AppendLine(Invariant($"session {session}"));
            bool allEnded = true;
            for (int index = 0; index < Prompts.Length; index++)
            {
                allEnded &= await TurnAsync(client, session, index, report, cancellationToken).ConfigureAwait(false);
            }

            JournalView journal = await JournalView.ReadAsync(client, CancellationToken.None).ConfigureAwait(false);
            await WriteJournalAsync(journal, Path.Combine(Output, "journal.jsonl")).ConfigureAwait(false);
            report.AppendLine("approvals: " + string.Join("; ", client.Asked));
            report.AppendLine("activity: " + string.Join(", ", client.Activity.OrderBy(static one => one.Key, StringComparer.Ordinal).Select(static one => Invariant($"{one.Key} {one.Value}"))));
            await File.WriteAllTextAsync(Path.Combine(Output, "turns.txt"), report.ToString(), CancellationToken.None).ConfigureAwait(false);
            await Console.Out.WriteAsync(report.ToString()).ConfigureAwait(false);
            await client.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(granted.WorkspaceId), CancellationToken.None).ConfigureAwait(false);
            return allEnded ? 0 : 1;
        }

        private async Task<bool> TurnAsync(GateClient client, SessionId session, int index, StringBuilder report, CancellationToken cancellationToken)
        {
            long started = TimeProvider.System.GetTimestamp();
            using var stopper = new CancellationTokenSource();
            Task stopping = Task.CompletedTask;
            if (index == 0 && StopAfter > 0)
            {
                stopping = StopLaterAsync(client, session, TimeSpan.FromSeconds(StopAfter), stopper.Token);
            }

            if (index == 0 && KillAfter > 0)
            {
                // The Host dies mid-turn as a killed process does: nothing is disposed, nothing is flushed but what is durable.
                _ = TimeProvider.System.CreateTimer(static _ => Environment.FailFast("local trial: killed mid-turn"), null, TimeSpan.FromSeconds(KillAfter), Timeout.InfiniteTimeSpan);
            }

            try
            {
                Task<TurnResultBody> pending = GoalCriteria is { } goal && index == 0
                    ? client.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, new GoalStartBody(session, Prompts[index], goal), cancellationToken)
                    : client.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(session, Prompts[index]), cancellationToken);
                bool delivered = true;
                if (index == 0 && Steering is not null)
                {
                    delivered = false;
                    if (await Task.WhenAny(pending, client.FirstActivity).ConfigureAwait(false) == client.FirstActivity)
                    {
                        (SessionId active, TurnId turn) = await client.FirstActivity.ConfigureAwait(false);
                        delivered = active == session && (await client.CallAsync<TurnSteerBody, TurnSteerResultBody>(UiMethods.TurnSteer, new TurnSteerBody(session, turn, Steering), cancellationToken).ConfigureAwait(false)).Recorded;
                    }

                    report.AppendLine(delivered ? "update recorded" : "update not recorded");
                }

                TurnResultBody result = await pending.ConfigureAwait(false);
                if (GoalCriteria is not null && index == 0)
                {
                    GoalStateBody? state = (await client.CallAsync<GoalReadBody, GoalStatusBody>(UiMethods.GoalRead, new GoalReadBody(session), CancellationToken.None).ConfigureAwait(false)).Goal;
                    report.AppendLine(state is null ? "goal: none" : Invariant($"goal: {state.Phase}, {state.Turns} turns, last turn {state.LastTurn ?? "none"}, end {state.EndReason ?? state.StallReason ?? "none"}; spent {state.Spent.ModelRequests} requests, {state.Spent.ToolCalls} tool calls, {state.Spent.Tokens} tokens, {state.Spent.WallClockMs / 1000} s of {state.Limits.ModelRequests} requests, {state.Limits.ToolCalls} tool calls, {state.Limits.Tokens} tokens, {state.Limits.WallClockMs / 1000} s"));
                }

                string text = result.FinalText.Length > 600 ? result.FinalText[..600] + " [cut]" : result.FinalText;
                report.AppendLine(Invariant($"turn {index + 1}: {result.Outcome}, {result.Requests} requests, {TimeProvider.System.GetElapsedTime(started).TotalSeconds:F0} s, error {result.ErrorCode ?? "none"} {result.ErrorMessage}"));
                report.AppendLine("  final: " + text.ReplaceLineEndings(" / "));

                // The whole final text of the last turn, for the task set's checkers (design spec 10.8).
                await File.WriteAllTextAsync(Path.Combine(Output, "final.txt"), result.FinalText, CancellationToken.None).ConfigureAwait(false);
                return delivered && result.ErrorCode is null;
            }
            catch (Exception failed) when (failed is HostCallException or OperationCanceledException or IOException)
            {
                report.AppendLine(Invariant($"turn {index + 1}: the call failed after {TimeProvider.System.GetElapsedTime(started).TotalSeconds:F0} s: {failed.GetType().Name}: {failed.Message}"));
                return false;
            }
            finally
            {
                await stopper.CancelAsync().ConfigureAwait(false);
                await stopping.ConfigureAwait(false);
            }
        }

        private ProviderComposition Providers() =>
            new(Profile(), new Ag1.Host.Egress.SystemResolver(), new Ag1.Host.Egress.ProviderConnector(), Vault: null, [], ModelEgress: egress => new LocalTap(egress, Output, Fault));

        private Ag1.Domain.Providers.ProviderProfile Profile()
        {
            Ag1.Domain.Providers.ProviderProfile profile = Ag1.Domain.Providers.ProviderProfile.LocalDefault;
            profile = profile with { MaxOutputTokens = MaxOutput, ContextWindow = ContextWindow };
            profile = BaseUrl is null ? profile : profile with { BaseUrl = new Uri(BaseUrl) };
            return Model is null ? profile : profile with { Model = Model };
        }

        private async Task<SessionId> SessionAsync(GateClient client, WorkspaceId workspace, CancellationToken cancellationToken)
        {
            if (Resume is null)
            {
                return (await client.CallAsync<SessionCreateBody, SessionInfoBody>(UiMethods.SessionCreate, new SessionCreateBody(workspace, Mode: Access), cancellationToken).ConfigureAwait(false)).SessionId;
            }

            SessionId resumed = SessionId.Parse(Resume);
            try
            {
                await client.CallAsync<SessionRefBody, SessionInfoBody>(UiMethods.SessionResume, new SessionRefBody(resumed), cancellationToken).ConfigureAwait(false);
            }
            catch (HostCallException refused)
            {
                await Console.Out.WriteLineAsync("resume: " + refused.Message).ConfigureAwait(false);
            }

            return resumed;
        }

        private static async Task StopLaterAsync(GateClient client, SessionId session, TimeSpan after, CancellationToken cancellationToken)
        {
            try
            {
                var due = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                using (ITimer timer = TimeProvider.System.CreateTimer(static state => ((TaskCompletionSource)state!).TrySetResult(), due, after, Timeout.InfiniteTimeSpan))
                {
                    await due.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }

                TurnStopResultBody stopped = await client.CallAsync<SessionRefBody, TurnStopResultBody>(UiMethods.TurnStop, new SessionRefBody(session), CancellationToken.None).ConfigureAwait(false);
                await Console.Out.WriteLineAsync(Invariant($"stop asked after {after.TotalSeconds:F0} s: stopped {stopped.Stopped}")).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The turn ended first.
            }
        }

        private static async Task WriteJournalAsync(JournalView journal, string path)
        {
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            foreach (JournalEventBody one in journal.Events)
            {
                using var buffer = new MemoryStream();
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("seq", one.Seq);
                    writer.WriteString("stream", one.Stream);
                    writer.WriteString("type", one.Type);
                    writer.WriteString("at", one.OccurredUtc);
                    writer.WritePropertyName("payload");
                    one.Payload.WriteTo(writer);
                    writer.WriteEndObject();
                }

                buffer.WriteByte((byte)'\n');
                buffer.Position = 0;
                await buffer.CopyToAsync(file).ConfigureAwait(false);
            }
        }

        private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
