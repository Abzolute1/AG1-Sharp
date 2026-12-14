using System.Text;
using Ag1.Contracts.Model;
using Ag1.Domain.Policy;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The precondition of a write the model leaves out (row D-P8-104, plan revision 181): the harness takes it from the session's own last
/// read or write of the file and puts it into the call before the call is recorded, so the guarantee is the one a model's own value gave:
/// a file that changed since is refused, nothing is written, and its current sha256 is returned.
/// </summary>
public sealed class KnownStateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Hex(string content) => ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(content));

    private static async Task<KernelBench> BenchAsync(ReactiveModel model)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Tools.Edits();
        await bench.SetModeAsync(SessionMode.Standard);
        return bench;
    }

    [Fact]
    public async Task A_write_without_its_sha256_after_a_read_is_checked_against_what_the_session_read_and_recorded_with_it()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ => ModelScript.Call(("c2", "write", """{"path":"notes.txt","content":"two"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        Assert.Equal("two", bench.Tools.Files["notes.txt"]);
        string written = Encoding.UTF8.GetString(bench.Tools.ToolCalls.Last(static call => string.Equals(call.Tool, "write", StringComparison.Ordinal)).ArgsCanonical.Span);
        Assert.Contains($"\"expectedSha256\":\"{Hex("one")}\"", written, StringComparison.Ordinal);

        // The model's own call, as recorded and shown back, carries the value that was checked.
        ToolCallBlock shown = model.Requests[^1].Messages.OfType<AssistantMessage>().SelectMany(static answer => answer.Blocks.OfType<ToolCallBlock>()).Single(static call => string.Equals(call.Name, "write", StringComparison.Ordinal));
        Assert.Contains(Hex("one"), shown.ArgumentsText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_stale_model_supplied_sha256_is_replaced_by_the_newest_receipt_backed_state()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ => ModelScript.Call(("c2", "write", """{"path":"notes.txt","content":"two","expectedSha256":"0000000000000000000000000000000000000000000000000000000000000000"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        Assert.Equal("two", bench.Tools.Files["notes.txt"]);
        string written = Encoding.UTF8.GetString(bench.Tools.ToolCalls.Last(static call => string.Equals(call.Tool, "write", StringComparison.Ordinal)).ArgsCanonical.Span);
        Assert.Contains($"\"expectedSha256\":\"{Hex("one")}\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('0', 64), written, StringComparison.Ordinal);
    }

    /// <summary>
    /// An explicit <c>absent</c> is the model saying it creates the file, which it can say reliably, unlike a sha256 (review of 2026-12-10):
    /// it stands even when the session read or wrote the file before, so the write is refused, nothing is overwritten, and the model is
    /// told the file exists, that this session read or wrote it, and what to do.
    /// </summary>
    [Fact]
    public async Task An_explicit_absent_for_a_file_the_session_read_stands_and_the_write_is_refused_with_what_to_do()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ => ModelScript.Call(("c2", "write", """{"path":"notes.txt","content":"two","expectedSha256":"absent"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Create the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        ToolCallBlock recorded = model.Requests[^1].Messages.OfType<AssistantMessage>().SelectMany(static answer => answer.Blocks.OfType<ToolCallBlock>()).Single(static call => string.Equals(call.Name, "write", StringComparison.Ordinal));
        Assert.Contains("\"expectedSha256\":\"absent\"", recorded.ArgumentsText, StringComparison.Ordinal);
        string result = model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        Assert.Contains(Hex("one"), result, StringComparison.Ordinal);
        Assert.Contains("this session read or wrote it", result, StringComparison.Ordinal);
        Assert.Contains("leave expectedSha256 out to replace it", result, StringComparison.Ordinal);
    }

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

    [Fact]
    public async Task A_write_without_its_sha256_of_a_file_that_changed_since_the_session_read_it_is_refused_and_writes_nothing()
    {
        KernelBench? held = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ =>
            {
                // The user changes the file between the model's read and its write.
                held!.Tools.Files["notes.txt"] = "changed by the user";
                return ModelScript.Call(("c2", "write", """{"path":"notes.txt","content":"two"}"""));
            },
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        held = bench;
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        Assert.Equal("changed by the user", bench.Tools.Files["notes.txt"]);
        string result = model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content;
        Assert.Contains("is not in the state the call expects", result, StringComparison.Ordinal);
        Assert.Contains(Hex("changed by the user"), result, StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_its_own_write_the_session_s_state_of_the_file_is_the_write_s_and_a_change_by_someone_else_is_still_refused()
    {
        KernelBench? held = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "write", """{"path":"notes.txt","content":"two"}""")),
            _ => ModelScript.Call(("c2", "write", """{"path":"notes.txt","content":"three"}""")),
            _ =>
            {
                held!.Tools.Files["notes.txt"] = "changed by the user";
                return ModelScript.Call(("c3", "write", """{"path":"notes.txt","content":"four"}"""));
            },
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        held = bench;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Write the notes.", Ct);

        // A new file is created as absent; the next write expects the first one's result; the third finds the user's change and stops.
        string[] expected = [.. bench.Tools.ToolCalls.Where(static call => string.Equals(call.Tool, "write", StringComparison.Ordinal)).Select(static call => Encoding.UTF8.GetString(call.ArgsCanonical.Span))];
        Assert.Contains(expected, static args => args.Contains("\"expectedSha256\":\"absent\"", StringComparison.Ordinal));
        Assert.Contains(expected, args => args.Contains($"\"expectedSha256\":\"{Hex("two")}\"", StringComparison.Ordinal));
        Assert.Equal("changed by the user", bench.Tools.Files["notes.txt"]);
    }

    [Fact]
    public async Task A_write_without_its_sha256_of_a_file_the_session_never_read_is_refused_and_does_not_overwrite_it()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "write", """{"path":"notes.txt","content":"two"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        Assert.Contains(Hex("one"), model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
        Assert.DoesNotContain("this session read or wrote it", model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_edit_without_its_sha256_of_a_file_the_session_never_read_is_refused_with_what_to_do()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "edit", """{"path":"notes.txt","edits":[{"oldText":"one","newText":"two"}]}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Edit the notes.", Ct);

        Assert.Equal("one", bench.Tools.Files["notes.txt"]);
        Assert.DoesNotContain(bench.Tools.ToolCalls, static call => string.Equals(call.Tool, "edit", StringComparison.Ordinal));
        Assert.Contains("read it first", model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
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

    /// <summary>
    /// The head-to-head sprint of 2026-12-11, request 43: the model changed a file with its own shell command, and its edit of a place it
    /// had seen was refused twice, the second time carrying the file's current sha256 (the harness puts in its own last record of the
    /// file, so a sha256 the model copies from a refusal is not used); it then made the change with the shell, which checks nothing.
    /// Now the edit is made: its old text occurs once in the file as it is, and the tool host is sent the state the dry run found.
    /// </summary>
    [Fact]
    public async Task An_edit_after_the_models_own_shell_change_is_made_where_its_old_text_occurs_once()
    {
        KernelBench? held = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"ids.test.mjs"}""")),
            _ =>
            {
                // The model's own shell command (-replace ... | Set-Content) changes the file the session read.
                held!.Tools.Files["ids.test.mjs"] = "a(e.detail);\nb(e.message);\n";
                return ModelScript.Call(("c2", "edit", $$"""{"path":"ids.test.mjs","expectedSha256":"{{Hex("a(e.detail);\nb(e.message);\n")}}","edits":[{"oldText":"b(e.message);","newText":"b(e.detail);"}]}"""));
            },
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        held = bench;
        bench.Tools.Files["ids.test.mjs"] = "a(e.message);\nb(e.message);\n";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Use e.detail.", Ct);

        Assert.Equal("a(e.detail);\nb(e.detail);\n", bench.Tools.Files["ids.test.mjs"]);
        string sent = Encoding.UTF8.GetString(bench.Tools.ToolCalls.Last(static call => string.Equals(call.Tool, "edit", StringComparison.Ordinal)).ArgsCanonical.Span);

        // The call carries the session's own record (the read), not the sha256 the model wrote; the host is told what the dry run found.
        Assert.Contains($"\"expectedSha256\":\"{Hex("a(e.message);\nb(e.message);\n")}\"", sent, StringComparison.Ordinal);
        Assert.Contains($"\"previewedSha256\":\"{Hex("a(e.detail);\nb(e.message);\n")}\"", sent, StringComparison.Ordinal);
    }

    /// <summary>
    /// The step a refusal names works on the next try, always: a write over a file changed since it was read is refused, a write that copies
    /// the refusal's sha256 is refused again (the harness uses its own record), and after a read the write is made.
    /// </summary>
    [Fact]
    public async Task After_a_refused_write_a_read_makes_the_next_write_work()
    {
        KernelBench? held = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ =>
            {
                held!.Tools.Files["notes.txt"] = "formatted";
                return ModelScript.Call(("c2", "write", """{"path":"notes.txt","content":"two"}"""));
            },
            _ => ModelScript.Call(("c3", "write", $$"""{"path":"notes.txt","content":"two","expectedSha256":"{{Hex("formatted")}}"}""")),
            _ => ModelScript.Call(("c4", "read", """{"path":"notes.txt"}""")),
            _ => ModelScript.Call(("c5", "write", """{"path":"notes.txt","content":"two"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        held = bench;
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        Assert.Equal("two", bench.Tools.Files["notes.txt"]);
        string[] results = [.. model.Requests[^1].Messages.OfType<ToolResultMessage>().Select(static result => result.Content)];
        Assert.Contains("Next: read notes.txt again", results[1], StringComparison.Ordinal);
        Assert.Contains("Next: read notes.txt again", results[2], StringComparison.Ordinal);
        Assert.DoesNotContain("error", results[4], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_path_spelled_with_another_case_or_backslashes_finds_the_state_of_the_file_read()
    {
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"src/notes.txt"}""")),
            _ => ModelScript.Call(("c2", "write", """{"path":"SRC\\Notes.TXT","content":"two"}""")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Tools.Files["src/notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        string written = Encoding.UTF8.GetString(bench.Tools.ToolCalls.Last(static call => string.Equals(call.Tool, "write", StringComparison.Ordinal)).ArgsCanonical.Span);
        Assert.Contains($"\"expectedSha256\":\"{Hex("one")}\"", written, StringComparison.Ordinal);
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

    [Theory]
    [InlineData("ws:/notes.txt")]
    [InlineData("./notes.txt")]
    [InlineData(@"C:\\work\\app\\notes.txt")]
    [InlineData("/c/work/app/notes.txt")]
    public async Task A_write_without_its_sha256_of_a_file_spelled_as_the_catalog_forgives_finds_the_state_of_that_file(string spelled)
    {
        // Dev run of 2026-12-10: the state was looked up under the path as the model wrote it, so ws:/notes.txt found no read of
        // notes.txt, was given absent, and was refused although the session had read the file.
        var model = new ReactiveModel(
            _ => ModelScript.Call(("c1", "read", """{"path":"notes.txt"}""")),
            _ => ModelScript.Call(("c2", "write", "{\"path\":\"" + spelled + "\",\"content\":\"two\"}")),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model);
        bench.Catalog = Tools.Catalog.ToolCatalog.CreateDefault().ForWorkspace(@"C:\work\app");
        bench.Tools.Files["notes.txt"] = "one";
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Replace the notes.", Ct);

        Assert.Equal("two", bench.Tools.Files["notes.txt"]);
        string written = Encoding.UTF8.GetString(bench.Tools.ToolCalls.Last(static call => string.Equals(call.Tool, "write", StringComparison.Ordinal)).ArgsCanonical.Span);
        Assert.Contains($"\"expectedSha256\":\"{Hex("one")}\"", written, StringComparison.Ordinal);
    }
}
