using System.Text.Json.Nodes;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// Absolute paths inside the workspace (audit 2026-12-02, T8): a session's calls are prepared with the catalog of the root its
/// workspace was granted at, so a path below that root given by its full path is the path below it, in the Kernel that runs the
/// call and in the Host that describes it; a full path anywhere else is refused with the form to give instead.
/// </summary>
public sealed class WorkspacePathTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_read_of_an_absolute_path_inside_the_workspace_runs_and_one_outside_is_refused_with_the_form_to_use()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        string elsewhere = bench.NewDirectory("elsewhere");
        Directory.CreateDirectory(Path.Combine(root, "src"));
        await File.WriteAllTextAsync(Path.Combine(root, "src", "notes.txt"), "inside\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(elsewhere, "secret.txt"), "outside\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(
                ("c1", "read", Read(Path.Combine(root, "src", "notes.txt"))),
                ("c2", "read", Read(Path.Combine(elsewhere, "secret.txt")))),
            ModelScript.Say("Read.")));

        await owner.PromptAsync(session.SessionId, "Read them.");

        // The Kernel ran the first as src/notes.txt, and never prepared the second, so no other read ran.
        var reads = new List<ToolReceipt>();
        foreach (OpSucceeded succeeded in (await bench.EventsAsync()).OfType<OpSucceeded>())
        {
            ToolReceipt receipt = await bench.ReceiptAsync(succeeded.ResultDigest);
            if (string.Equals(receipt.Tool, "read", StringComparison.Ordinal))
            {
                reads.Add(receipt);
            }
        }

        Assert.Equal("src/notes.txt", Assert.Single(reads).Data.GetProperty("path").GetString());

        // The Host describes the calls as the Kernel prepared them: the first done, the second refused, saying what to give.
        ConversationTurnBody turn = Assert.Single((await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1))).Turns);
        IReadOnlyList<ConversationCallBody> calls = turn.Answers[0].Calls!;
        Assert.Equal([CallOutcomes.Done, CallOutcomes.Refused], calls.Select(static call => call.Outcome), StringComparer.Ordinal);
        Assert.Contains("Give a path relative to the workspace root, with / between folders", calls[1].Detail, StringComparison.Ordinal);
    }

    private static string Read(string path) => new JsonObject { ["path"] = path }.ToJsonString();
}
