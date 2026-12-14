using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Host.Events;
using Ag1.Host.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The files a turn changed, on <c>conversation.read</c> (plan revision 81, design notes C26): derived from
/// the receipts whose effect is committed and that name a target, with the lines their diffs add and remove, and the commands
/// whose changes are not tracked.
/// </summary>
public sealed class ChangeCardTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_turn_lists_each_file_it_changed_once_with_its_lines_and_counts_its_commands()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\nworld\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        await owner.SetModeAsync("autonomous");
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(
                ("c1", "write", """{"path":"new.txt","content":"a\nb\n","expectedSha256":"absent"}"""),
                ("c2", "edit", $$"""{"path":"notes.txt","expectedSha256":"{{Sha("hello\nworld\n")}}","edits":[{"oldText":"world","newText":"there"}]}"""),
                ("c3", "write", $$"""{"path":"notes.txt","content":"hello\nthere\nmore\n","expectedSha256":"{{Sha("hello\nthere\n")}}"}"""),
                ("c4", "write", $$"""{"path":"notes.txt","content":"lost\n","expectedSha256":"{{Sha("not what it is")}}"}"""),
                ("c5", "read", """{"path":"notes.txt"}"""),
                ("c6", "shell", """{"command":"Set-Content -LiteralPath made.txt -Value x"}""")),
            ModelScript.Say("Changed.")));

        await owner.PromptAsync(session.SessionId, "Change things.");

        ConversationTurnBody turn = Assert.Single((await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1))).Turns);
        IReadOnlyList<ConversationCallBody> calls = turn.Answers[0].Calls!;
        Assert.Equal(
            [CallOutcomes.Done, CallOutcomes.Done, CallOutcomes.Done, CallOutcomes.Failed, CallOutcomes.Done, CallOutcomes.Done],
            calls.Select(static call => call.Outcome),
            StringComparer.Ordinal);
        Assert.Equal(
            [new ConversationChangeBody("new.txt", ChangeKinds.Created, 1, 2, 0), new ConversationChangeBody("notes.txt", ChangeKinds.Modified, 2, 2, 1)],
            turn.Changes!);
        Assert.Equal((null, 1), (turn.MoreChanges, turn.Commands));

        // The write refused at its preview, since the file is not in the state it expects, reads as failed with its reason.
        Assert.Equal(CallLevels.Failed, calls[3].Level);
        Assert.Contains("AG1-PTH-", calls[3].Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_turn_that_only_reads_has_no_card()
    {
        await using HostBench bench = await HostBench.StartAsync();
        string root = bench.NewDirectory();
        await File.WriteAllTextAsync(Path.Combine(root, "notes.txt"), "hello\n", Ct);
        TestClient owner = (await bench.ConnectAsync()).ApproveEverything();
        WorkspaceInfoBody workspace = await owner.GrantAsync(root);
        SessionInfoBody session = await owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script(
            ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            ModelScript.Say("Read.")));

        await owner.PromptAsync(session.SessionId, "Read it.");

        ConversationTurnBody turn = Assert.Single((await owner.CallAsync<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, new ConversationReadBody(session.SessionId, 1))).Turns);
        Assert.Equal((null, null, null), (turn.Changes, turn.MoreChanges, turn.Commands));
    }

    [Theory]
    [InlineData(null, "b", false, ChangeKinds.Created)]
    [InlineData("a", null, false, ChangeKinds.Deleted)]
    [InlineData("a", "b", false, ChangeKinds.Modified)]
    [InlineData("a", "a", false, ChangeKinds.Unchanged)]
    [InlineData(null, null, false, ChangeKinds.Unchanged)]
    [InlineData("a", "b", true, ChangeKinds.Uncertain)]
    [InlineData(null, "b", true, ChangeKinds.Uncertain)]
    public void A_paths_kind_comes_from_its_first_and_last_digests(string? before, string? after, bool uncertain, string kind) =>
        Assert.Equal(kind, TurnChanges.KindOf(Digest(before), Digest(after), uncertain));

    [Fact]
    public void A_diffs_lines_are_counted_without_its_header_and_with_an_added_line_that_looks_like_one()
    {
        Assert.Equal((2, 1), TurnChanges.Count("--- a/x\n+++ b/x\n@@ -1,2 +1,3 @@\n same\n-old\n+new\n++++ looks like a header\n\\ No newline at end of file\n"));
        Assert.Equal((1, 0), TurnChanges.Count("--- /dev/null\n+++ b/x\n@@ -0,0 +1 @@\n+one\n"));
        Assert.Equal((0, 0), TurnChanges.Count(string.Empty));
        Assert.Equal((1, 1), TurnChanges.Count("+a\n-b\n"));
    }

    [Fact]
    public void Previews_and_reads_are_not_changes_a_failed_change_is_uncertain_and_a_missing_diff_leaves_no_lines()
    {
        var changes = new TurnChanges();
        changes.Add(Receipt("write", EffectCertainty.None, null, "a.txt", null, "b"), mutatesWorkspace: true, "+x\n");
        changes.Add(Receipt("read", EffectCertainty.None, null, null, null, null), mutatesWorkspace: false, null);
        changes.Add(Receipt("web_fetch", EffectCertainty.Committed, null, null, null, null), mutatesWorkspace: false, null);
        Assert.False(changes.Any);

        changes.Add(Receipt("write", EffectCertainty.Committed, null, "b.txt", "a", "b"), mutatesWorkspace: true, "--- a/b.txt\n+++ b/b.txt\n+x\n");
        changes.Add(Receipt("restore", EffectCertainty.Committed, new ToolFailure("AG1-X", ErrorClass.Conflict, "unknown"), "b.txt", "b", null), mutatesWorkspace: false, null);
        changes.Add(Receipt("shell", EffectCertainty.Committed, null, null, null, null), mutatesWorkspace: true, null);
        changes.Add(Receipt("job", EffectCertainty.Committed, new ToolFailure("AG1-Y", ErrorClass.External, "gone"), null, null, null), mutatesWorkspace: true, null);

        ConversationTurnBody turn = changes.Onto(Empty());
        Assert.Equal([new ConversationChangeBody("b.txt", ChangeKinds.Uncertain, 2)], turn.Changes!);
        Assert.Equal((null, 2), (turn.MoreChanges, turn.Commands));
    }

    [Fact]
    public void A_path_is_judged_from_its_first_digest_and_its_last_and_a_first_change_that_failed_is_uncertain()
    {
        var changes = new TurnChanges();
        changes.Add(Receipt("write", EffectCertainty.Committed, null, "made.txt", null, "b"), mutatesWorkspace: true, "+b\n");
        changes.Add(Receipt("restore", EffectCertainty.Committed, null, "made.txt", "b", null), mutatesWorkspace: false, "-b\n");
        changes.Add(Receipt("restore", EffectCertainty.Committed, new ToolFailure("AG1-X", ErrorClass.Conflict, "unknown"), "lost.txt", "a", null), mutatesWorkspace: false, null);

        Assert.Equal(
            [new ConversationChangeBody("made.txt", ChangeKinds.Unchanged, 2, 1, 1), new ConversationChangeBody("lost.txt", ChangeKinds.Uncertain, 1)],
            changes.Onto(Empty()).Changes!);
    }

    [Fact]
    public void A_card_lists_at_most_its_bound_and_counts_the_rest_and_commands_alone_make_one()
    {
        var many = new TurnChanges();
        for (int index = 0; index < ConversationLimits.MaxChanges + 3; index++)
        {
            many.Add(Receipt("write", EffectCertainty.Committed, null, $"f{index}.txt", null, "b"), mutatesWorkspace: true, "+x\n");
        }

        ConversationTurnBody listed = many.Onto(Empty());
        Assert.Equal((ConversationLimits.MaxChanges, 3, null), (listed.Changes!.Count, listed.MoreChanges, listed.Commands));
        Assert.Equal("f0.txt", listed.Changes[0].Path);

        var commands = new TurnChanges();
        commands.Add(Receipt("check", EffectCertainty.Committed, null, null, null, null), mutatesWorkspace: true, null);
        Assert.Equal((null, null, 1), (commands.Onto(Empty()).Changes, commands.Onto(Empty()).MoreChanges, commands.Onto(Empty()).Commands));
        Assert.Same(Empty(), new TurnChanges().Onto(Empty()));
    }

    private static readonly ConversationTurnBody EmptyTurn = new(default, 1, string.Empty, false, []);

    private static ConversationTurnBody Empty() => EmptyTurn;

    private static string Sha(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static Sha256Digest? Digest(string? text) => text is null ? null : Sha256Digest.Compute(Encoding.UTF8.GetBytes(text));

    private static ToolReceipt Receipt(string tool, EffectCertainty effect, ToolFailure? error, string? path, string? before, string? after) =>
        new(tool, effect, error, path is null ? null : new TargetChange(path, Digest(before), Digest(after)), [], JsonDocument.Parse("{}").RootElement.Clone());
}
