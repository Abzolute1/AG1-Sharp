using System.Text;
using Ag1.Contracts.Model;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Executor.KnownStateSetup;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>Preconditions on dependent file operations issued in a single model response.</summary>
public sealed class SameAnswerEditTests
{
    /// <summary>
    /// The call that runs is the call that was recorded, so its result is the one the model is told (2026-12-10): a write without its
    /// sha256 after a read in the same answer was recorded before the read ran, as a new file, and is refused with the file's current
    /// sha256; it is never run with another precondition and then reported as not run.
    /// </summary>
    [Fact]
    public async Task A_same_answer_read_then_write_runs_as_recorded_and_the_model_is_told_its_real_result()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(
                ("c1", "read", """{"path":"notes.txt"}"""),
                ("c2", "write", """{"path":"notes.txt","content":"two"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        ToolCallBlock recorded = model.Requests[^1].Messages.OfType<AssistantMessage>().SelectMany(static answer => answer.Blocks.OfType<ToolCallBlock>()).Single(static call => string.Equals(call.Name, "write", StringComparison.Ordinal));
        Assert.Contains("\"expectedSha256\":\"absent\"", recorded.ArgumentsText, StringComparison.Ordinal);
        string result = model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        Assert.DoesNotContain("was not run", result, StringComparison.Ordinal);
        Assert.Contains(Hex("one"), result, StringComparison.Ordinal);
    }

    /// <summary>
    /// A precondition the model gave for a file the session has no state of is used as it came (2026-12-10): not replaced by a guess of
    /// <c>absent</c>, and not replaced at run time by the state an earlier call of the same answer left, so each call is told its own
    /// result. Here the second write names the state the first left, and the third a state the file is not in.
    /// </summary>
    [Fact]
    public async Task Writes_with_their_own_sha256_in_one_answer_each_run_as_given_and_are_told_their_own_result()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(
                ("c1", "write", $$"""{"path":"notes.txt","content":"two","expectedSha256":"{{Hex("one")}}"}"""),
                ("c2", "write", $$"""{"path":"notes.txt","content":"three","expectedSha256":"{{Hex("two")}}"}"""),
                ("c3", "write", $$"""{"path":"notes.txt","content":"lost","expectedSha256":"{{Hex("not what it is")}}"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Change the notes.", Ct);

        Assert.Equal("three", bench.Tools.Files["notes.txt"]);
        string[] results = [.. model.Requests[^1].Messages.OfType<ToolResultMessage>().TakeLast(3).Select(static result => result.Content)];
        Assert.All(results, static result => Assert.DoesNotContain("was not run", result, StringComparison.Ordinal));
        Assert.Contains("is not in the state the call expects", results[2], StringComparison.Ordinal);
    }

    /// <summary>
    /// The call that runs is the call that was recorded (review of 2026-12-10): an edit without its sha256 after a read of the same file in
    /// the same answer was recorded with no precondition, since the session had no state of the file then. It is refused as recorded and
    /// the file is untouched; it is never filled from the read's fresh state at run time, run, and then reported to the model as refused.
    /// </summary>
    [Fact]
    public async Task A_same_answer_read_then_edit_without_its_sha256_is_refused_as_recorded_and_changes_nothing()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(
                ("c1", "read", """{"path":"notes.txt"}"""),
                ("c2", "edit", """{"path":"notes.txt","edits":[{"oldText":"one","newText":"two"}]}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Edit the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => string.Equals(call.Tool, "edit", StringComparison.Ordinal));
        ToolCallBlock recorded = model.Requests[^1].Messages.OfType<AssistantMessage>().SelectMany(static answer => answer.Blocks.OfType<ToolCallBlock>()).Single(static call => string.Equals(call.Name, "edit", StringComparison.Ordinal));
        Assert.DoesNotContain("expectedSha256", recorded.ArgumentsText, StringComparison.Ordinal);
        string result = model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        Assert.Contains("read it first", result, StringComparison.Ordinal);
    }

    /// <summary>Two writes of one new path in one answer are both recorded as new files: the first creates it, the second is refused with its sha256.</summary>
    [Fact]
    public async Task Two_same_answer_writes_of_a_new_path_create_it_once_and_the_second_is_refused_with_its_state()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(
                ("c1", "write", """{"path":"notes.txt","content":"one"}"""),
                ("c2", "write", """{"path":"notes.txt","content":"two"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Write the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        string[] results = [.. model.Requests[^1].Messages.OfType<ToolResultMessage>().TakeLast(2).Select(static result => result.Content)];
        Assert.All(results, static result => Assert.DoesNotContain("was not run", result, StringComparison.Ordinal));
        Assert.Contains(Hex("one"), results[1], StringComparison.Ordinal);
    }

    /// <summary>An edit after a write of a new path in one answer was recorded with no state of the file, and is refused as recorded.</summary>
    [Fact]
    public async Task A_same_answer_write_then_edit_of_a_new_path_creates_it_and_the_edit_is_refused_as_recorded()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(
                ("c1", "write", """{"path":"notes.txt","content":"one"}"""),
                ("c2", "edit", """{"path":"notes.txt","edits":[{"oldText":"one","newText":"two"}]}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Write the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => string.Equals(call.Tool, "edit", StringComparison.Ordinal));
        Assert.Contains("read it first", model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two edits of a file read in an earlier answer are both recorded with that read's state: the first runs, and the second finds the
    /// file changed by the first. Its old text occurs once in the file as it is, so it is made there too (2026-12-11; until then it was
    /// refused, and a weak model went on with the shell), on the state its dry run found; each is told its own result.
    /// </summary>
    [Fact]
    public async Task Two_same_answer_edits_after_a_read_run_both_when_each_old_text_occurs_once()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ => ModelScript.Call(
                ("c2", "edit", """{"path":"notes.txt","edits":[{"oldText":"one","newText":"two"}]}"""),
                ("c3", "edit", """{"path":"notes.txt","edits":[{"oldText":"two","newText":"three"}]}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Edit the notes.", Ct);

        Assert.Equal("three", bench.Tools.Files["notes.txt"]);
        string[] results = [.. model.Requests[^1].Messages.OfType<ToolResultMessage>().TakeLast(2).Select(static result => result.Content)];
        Assert.All(results, static result => Assert.DoesNotContain("was not run", result, StringComparison.Ordinal));
        string second = Encoding.UTF8.GetString(bench.Tools.ToolCalls.Last(static call => string.Equals(call.Tool, "edit", StringComparison.Ordinal)).ArgsCanonical.Span);
        Assert.Contains($"\"expectedSha256\":\"{Hex("one")}\"", second, StringComparison.Ordinal);
        Assert.Contains($"\"previewedSha256\":\"{Hex("two")}\"", second, StringComparison.Ordinal);
    }

    /// <summary>Two edits of a file the session has no state of, in one answer, are both refused for want of one; the file is untouched.</summary>
    [Fact]
    public async Task Two_same_answer_edits_of_a_file_never_read_are_both_refused_and_change_nothing()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(
                ("c1", "edit", """{"path":"notes.txt","edits":[{"oldText":"one","newText":"two"}]}"""),
                ("c2", "edit", """{"path":"notes.txt","edits":[{"oldText":"two","newText":"three"}]}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Edit the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        string[] results = [.. model.Requests[^1].Messages.OfType<ToolResultMessage>().TakeLast(2).Select(static result => result.Content)];
        Assert.All(results, static result => Assert.Contains("read it first", result, StringComparison.Ordinal));
    }
}
