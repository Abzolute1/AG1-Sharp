using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Scenarios.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;
using static Ag1.Kernel.Tests.Support.CompletionBench;

namespace Ag1.Scenarios.Tests.Exam;

/// <summary>
/// §11's EX-A2, the crash storm (plan revision 131, design notes H10): a goal of 60 writes and its checks,
/// the Host killed at 10 fixed points, each while a write runs, and resumed each time. The goal ends <c>Completed</c>; every
/// mutating operation has exactly one <c>op.started</c>; every event the journal held before a kill is still there after it,
/// in order; and the journal's full verification passes after every restart.
/// </summary>
public sealed class ExamA2Tests
{
    private const int Writes = 60;

    /// <summary>The writes the Host dies in: ten of the sixty, spread over the goal, fixed so that the run is the same every time.</summary>
    private static readonly int[] Kills = [4, 9, 15, 21, 26, 32, 38, 45, 51, 57];

    /// <summary>How long a kill point may take to be reached: far more than the writes before it need.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ten_kills_in_a_sixty_call_goal_complete_with_no_duplicated_side_effect_no_lost_event_and_a_valid_journal()
    {
        var steps = new List<Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>>();
        for (int note = 1; note <= Writes; note++)
        {
            string arguments = "{\"path\":\"" + Note(note) + "\",\"content\":\"note " + note.ToString(CultureInfo.InvariantCulture) + "\",\"expectedSha256\":\"absent\"}";
            steps.Add(_ => Call("write", arguments));
        }

        steps.Add(_ => Check("build"));
        steps.Add(_ => Check("test"));
        steps.Add(requests => Complete(Receipts(requests)));
        steps.Add(_ => ModelScript.Say("Done after ten restarts."));
        var model = new ReactiveModel([.. steps]);
        await using KernelBench bench = await KernelBench.CreateAsync();
        await AutonomousAsync(bench, model, "dotnet.exe");
        FixtureWorkspace.Load(bench.Tools);
        var dying = Kills.ToDictionary(static kill => Note(kill), static _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), StringComparer.Ordinal);
        foreach ((string path, TaskCompletionSource started) in dying)
        {
            bench.Tools.Hang("write", started, call => !call.IsPreview && string.Equals(call.Text("path"), path, StringComparison.Ordinal));
        }

        SessionActor session = await bench.StartSessionAsync();
        Task running = session.StartGoalAsync(new GoalSpec("Write the sixty notes, then make the tests pass", [], GoalMode.Direct), Ct);
        foreach (int kill in Kills)
        {
            if (await Task.WhenAny(dying[Note(kill)].Task, running).WaitAsync(Bound, Ct) != dying[Note(kill)].Task)
            {
                string failure = string.Empty;
                try
                {
                    await running;
                }
                catch (Domain.Errors.Ag1Exception ended)
                {
                    failure = ended.Message + " | ";
                }

                Assert.Fail(failure + "the goal's turn ended before write " + kill.ToString(CultureInfo.InvariantCulture) + " ran: " + string.Join(", ", (await bench.EventsAsync(session.SessionId)).TakeLast(70).Select(static payload => payload is TurnEnded ended ? "TurnEnded(" + ended.Outcome + ")" : payload is OpProposed proposed ? "Proposed(" + proposed.Kind + ")" : payload.GetType().Name)));
            }
            IReadOnlyList<(string Type, Sha256Digest Payload)> acknowledged = await bench.FingerprintAsync();

            await bench.CrashAndRestartAsync();
            await Assert.ThrowsAnyAsync<Exception>(() => running);

            // Nothing the journal held before the kill is missing or changed after it, and the whole journal verifies.
            IReadOnlyList<(string Type, Sha256Digest Payload)> recovered = await bench.FingerprintAsync();
            Assert.Equal(acknowledged, recovered.Take(acknowledged.Count));
            Assert.True(bench.Journal.Verify().IsValid, "the journal did not verify after the kill in write " + kill.ToString(CultureInfo.InvariantCulture));
            SessionActor resumed = await bench.OpenSessionAsync(session.SessionId);
            await resumed.ResumeAsync(Ct);
            session = resumed;
            running = resumed.PromptAsync("The Host restarted; continue the goal.", Ct);
        }

        // The goal's whole default window: the crash storm is the scenario, not context pressure (EX-A4 is that).
        await running;
        for (int turn = 0; turn < 5 && !(await bench.EventsAsync(session.SessionId)).OfType<GoalCompleted>().Any(); turn++)
        {
            await session.PromptAsync("Continue the goal.", Ct);
        }

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<GoalCompleted>());
        Assert.Equal(Kills.Length, events.OfType<OpInterrupted>().Count());

        // No side effect twice: every mutating operation started once at most, and the writes the Host died in never again.
        HashSet<Domain.Ids.OperationId> mutating = [.. events.OfType<OpProposed>().Where(static proposed => proposed.Kind is "write").Select(static proposed => proposed.OperationId)];
        Assert.True(mutating.Count >= Writes - Kills.Length, mutating.Count.ToString(CultureInfo.InvariantCulture) + " writes proposed");
        Assert.All(events.OfType<OpStarted>().Where(started => mutating.Contains(started.OperationId)).GroupBy(static started => started.OperationId), static starts => Assert.Single(starts));
        Assert.Equal(Writes - Kills.Length, Enumerable.Range(1, Writes).Count(note => bench.Tools.Files.ContainsKey(Note(note))));
        Assert.True(bench.Journal.Verify().IsValid);
    }

    private static string Note(int note) => "notes/n" + note.ToString(CultureInfo.InvariantCulture) + ".md";
}
