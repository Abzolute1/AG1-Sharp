using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.LiveSmoke;

/// <summary>
/// The extended run (<c>--extended</c>): scenarios g to m in order, each in a temporary workspace of its own under the run's folder,
/// granted for it and revoked after it, each under its own <see cref="ScenarioCap"/>. A scenario its cap stops is judged on what it
/// did and the next one starts; the run's budget or request limit stopping the run leaves the rest not run.
/// </summary>
internal static class ExtendedRun
{
    /// <summary>Runs g to m with <paramref name="context"/>, whose workspace is the run's first; each scenario gets one of its own.</summary>
    public static async Task<List<ScenarioResult>> RunAsync(ScenarioContext context, string run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var results = new List<ScenarioResult>();
        void Add(ScenarioResult result)
        {
            results.Add(result);
            context.Transcript.Write(new TranscriptLine("scenario", Scenario: result));
        }

        bool Stopped() => context.Guard.BudgetStop is not null;
        Add(await InAsync(context, run, "g", ExtendedFiles.Reasoning(), (inside, cap) => ReasoningScenario.RunAsync(inside, cap, cancellationToken), cancellationToken).ConfigureAwait(false));
        if (!Stopped())
        {
            // h and i share one session on the small-window profile: i compacts what h filled.
            ScenarioResult recall = await InAsync(context, run, "h", ExtendedFiles.Recall(), async (inside, cap) =>
            {
                (ScenarioResult stub, SessionId session) = await StubScenario.RunAsync(inside, cap, cancellationToken).ConfigureAwait(false);
                Add(stub);
                if (!Stopped())
                {
                    Add(await InAsync(inside, "i", (again, compactionCap) => CompactionScenario.RunAsync(again, session, compactionCap, cancellationToken)).ConfigureAwait(false));
                }

                return stub;
            }, cancellationToken).ConfigureAwait(false);
            if (!results.Contains(recall))
            {
                Add(recall);
            }
        }

        (string Id, IReadOnlyDictionary<string, string> Files, Func<ScenarioContext, ScenarioCap, Task<ScenarioResult>> Body)[] rest =
        [
            ("j", ExtendedFiles.StateTools(), (inside, cap) => StateToolsScenario.RunAsync(inside, cap, cancellationToken)),
            ("k", ExtendedFiles.Subagent(), (inside, cap) => SubagentScenario.RunAsync(inside, cap, cancellationToken)),
            ("l", ExtendedFiles.Goal(), (inside, cap) => GoalScenario.RunAsync(inside, cap, cancellationToken)),
            ("m", new Dictionary<string, string>(StringComparer.Ordinal), (inside, cap) => WebScenario.RunAsync(inside, cap, cancellationToken)),
        ];
        foreach ((string id, IReadOnlyDictionary<string, string> files, Func<ScenarioContext, ScenarioCap, Task<ScenarioResult>> body) in rest)
        {
            if (!Stopped())
            {
                Add(await InAsync(context, run, id, files, body, cancellationToken).ConfigureAwait(false));
            }
        }

        foreach ((string id, string title, int _, long _) in ExtendedPlan.Scenarios.Where(one => !results.Exists(result => string.Equals(result.Id, one.Id, StringComparison.Ordinal))))
        {
            Add(ScenarioResult.NotRun(id, title, "the run stopped: " + (context.Guard.BudgetStop ?? "an earlier scenario ended it")));
        }

        return results;
    }

    /// <summary>Runs <paramref name="body"/> in a new workspace holding <paramref name="files"/>, under a fresh cap of scenario <paramref name="id"/>.</summary>
    private static async Task<ScenarioResult> InAsync(ScenarioContext context, string run, string id, IReadOnlyDictionary<string, string> files, Func<ScenarioContext, ScenarioCap, Task<ScenarioResult>> body, CancellationToken cancellationToken)
    {
        string root = Directory.CreateDirectory(Path.Combine(run, "workspace-" + id)).FullName;
        foreach ((string name, string text) in files)
        {
            string path = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text, cancellationToken).ConfigureAwait(false);
        }

        WorkspaceInfoBody workspace = await context.Client.CallAsync<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, new WorkspaceGrantBody(root), cancellationToken).ConfigureAwait(false);
        try
        {
            return await InAsync(context with { Workspace = workspace.WorkspaceId, WorkspaceRoot = root }, id, body).ConfigureAwait(false);
        }
        finally
        {
            await context.Client.CallAsync<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, new WorkspaceRefBody(workspace.WorkspaceId), CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Runs <paramref name="body"/> under a fresh cap of scenario <paramref name="id"/>; a call the Host refuses fails the scenario, not the run.</summary>
    private static async Task<ScenarioResult> InAsync(ScenarioContext context, string id, Func<ScenarioContext, ScenarioCap, Task<ScenarioResult>> body)
    {
        try
        {
            return await body(context, ExtendedPlan.Cap(id)).ConfigureAwait(false);
        }
        catch (HostCallException refused)
        {
            context.Guard.Stage = GateStage.Idle;
            context.Client.Allowed = [];
            return new ScenarioResult(id, ExtendedPlan.Title(id), Verdict.Fail, ["the Host refused a call of the scenario: " + refused.Message], []);
        }
    }
}
