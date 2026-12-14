using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Policy;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Memory;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The <c>memory</c> tool (design spec P4.4 contract 4, AC-4.04; plan revision 38, S3): one versioned document per
/// scope, changed by compare-and-swap; at most 40 active entries; every source checked against the journal and the
/// file; a write asks when the session is tainted, and a user write always asks; the tail shows at most 16 entries,
/// core first, each on one line, and marks an entry whose file has changed since it was cited.
/// </summary>
public sealed class MemoryToolTests
{
    /// <summary>The label of the approval's field that holds the exact text of a write about the user.</summary>
    private const string SavedForEverySession = "Kept about you and given to the model in every session";

    private static int _calls;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_entry_is_added_updated_archived_and_listed_and_each_write_is_a_new_version_of_the_document()
    {
        string id = string.Empty;
        var model = new ReactiveModel(
            _ => Call("memory", """{"op":"add","scope":"workspace","kind":"decision","text":"Tests run with --no-build.","component":"build"}"""),
            requests => Call("memory", $$"""{"op":"update","scope":"workspace","id":"{{id = Single(requests, "mem")}}","text":"Tests run with --no-build after a build.","priority":"core"}"""),
            _ => Call("memory", """{"op":"add","scope":"workspace","kind":"fact","text":"The journal is SQLite."}"""),
            _ => Call("memory", """{"op":"list"}"""),
            _ => Call("memory", $$"""{"op":"archive","scope":"workspace","id":"{{id}}"}"""),
            _ => Call("memory", $$"""{"op":"update","scope":"workspace","id":"{{id}}","text":"Too late."}"""),
            _ => Call("memory", """{"op":"list","scope":"workspace"}"""),
            _ => ModelScript.Say("Remembered."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        MemoryWritten[] writes = [.. events.OfType<MemoryWritten>()];
        Assert.Equal([1, 2, 3, 4], writes.Select(static write => write.Version));
        Assert.Null(writes[0].PreviousDigest);
        Assert.Equal([.. writes.Take(3).Select(static write => (Sha256Digest?)write.Digest)], writes.Skip(1).Select(static write => write.PreviousDigest));
        Assert.Equal([1, 1, 2, 1], writes.Select(static write => write.ActiveEntries));
        Assert.All(writes, static write => Assert.Equal(MemoryScope.Workspace, write.Scope));

        // The stored document is the whole of it: the archived entry stays, inactive, with its last text.
        MemoryDocument stored = MemoryDocument.Decode(await ReceiptStore.ReadAsync(bench.Ports.Blobs, writes[^1].Digest, Ct));
        MemoryEntry archived = stored.Entries.Single(entry => string.Equals(entry.Id.ToString(), id, StringComparison.Ordinal));
        Assert.Equal((false, true, "Tests run with --no-build after a build.", "build"), (archived.Active, archived.Core, archived.Text, archived.Component));

        // Both scopes are listed, then only the workspace's, the archived entry after the active one; an archived entry does not change.
        using JsonDocument both = Result(model, 4);
        Assert.Equal(2, both.RootElement.GetProperty("workspace").GetProperty("entries").GetArrayLength());
        Assert.Equal(0, both.RootElement.GetProperty("user").GetProperty("version").GetInt32());
        using JsonDocument one = Result(model, 7);
        Assert.False(one.RootElement.TryGetProperty("user", out _));
        Assert.Equal(
            [("The journal is SQLite.", "active"), ("Tests run with --no-build after a build.", "archived")],
            one.RootElement.GetProperty("workspace").GetProperty("entries").EnumerateArray().Select(static entry => (entry.GetProperty("text").GetString(), entry.GetProperty("state").GetString())));
        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
        Assert.DoesNotContain(bench.Tools.Calls, static call => string.Equals(call.Tool, "memory", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_note_needs_only_its_text_its_kind_can_change_and_an_archived_one_is_found_and_restored()
    {
        // The live campaign of 2026-12-04: a simple note took five fields, kind could not change, and an archived entry was gone for good.
        string id = string.Empty;
        var model = new ReactiveModel(
            _ => Call("memory", """{"op":"add","text":"The build needs the Node toolchain."}"""),
            requests => Call("memory", $$"""{"op":"update","id":"{{id = Single(requests, "mem")}}","kind":"breakage"}"""),
            _ => Call("memory", $$"""{"op":"archive","id":"{{id}}"}"""),
            _ => Call("memory", """{"op":"list","query":"node TOOLCHAIN"}"""),
            _ => Call("memory", $$"""{"op":"restore","id":"{{id}}"}"""),
            _ => ModelScript.Say("Kept."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<OpFailed>());
        MemoryWritten[] writes = [.. events.OfType<MemoryWritten>()];
        Assert.Equal([1, 1, 0, 1], writes.Select(static write => write.ActiveEntries));
        using JsonDocument found = Result(model, 4);
        JsonElement entry = Assert.Single(found.RootElement.GetProperty("workspace").GetProperty("entries").EnumerateArray().ToList());
        Assert.Equal(("breakage", "archived"), (entry.GetProperty("kind").GetString(), entry.GetProperty("state").GetString()));
        MemoryEntry restored = Assert.Single(MemoryDocument.Decode(await ReceiptStore.ReadAsync(bench.Ports.Blobs, writes[^1].Digest, Ct)).Entries);
        Assert.Equal((true, "breakage", MemoryScope.Workspace), (restored.Active, restored.Kind, writes[^1].Scope));
    }

    [Fact]
    public async Task The_41st_active_entry_is_refused_before_anything_is_stored()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call([.. Enumerable.Range(1, 41).Select(static n => (string.Create(CultureInfo.InvariantCulture, $"m{n}"), "memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"Fact {{n}}."}"""))]),
            ModelScript.Say("Full."));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember everything", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(40, events.OfType<MemoryWritten>().Count());
        Assert.Equal(ErrorCodes.ProjectionCapacity.Value, Assert.Single(events.OfType<OpFailed>()).ErrorCode);
    }

    [Fact]
    public async Task A_source_that_does_not_resolve_or_a_file_that_differs_is_refused()
    {
        string hello = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(
                ("m1", "memory", """{"op":"add","scope":"workspace","kind":"fact","text":"It was built.","sources":["receipt:opn_0000000000000000000000000000beef"]}"""),
                ("m2", "memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"It says hello.","sources":["file:notes.txt@sha256:{{hello}}"]}"""),
                ("m3", "memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"It says hello.","sources":["file:../outside.txt@sha256:{{hello}}"]}""")),
            ModelScript.Say("Checked."));
        bench.Tools.Files["notes.txt"] = "goodbye";
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Digests(bench, call.Arguments))));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember", Ct);

        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<MemoryWritten>());
        Assert.Equal(
            [ErrorCodes.ReferenceUnresolved.Value, ErrorCodes.ReferenceUnresolved.Value, ErrorCodes.ReferenceUnresolved.Value],
            events.OfType<OpFailed>().Select(static failed => failed.ErrorCode),
            StringComparer.Ordinal);
    }

    [Fact]
    public async Task A_write_made_while_another_session_wrote_is_refused_and_names_the_current_version()
    {
        SessionActor? other = null;
        bool held = false;
        var model = new ReactiveModel(
            _ => Call("memory", """{"op":"add","scope":"workspace","kind":"fact","text":"Mine."}"""),
            _ => Call("memory", """{"op":"add","scope":"workspace","kind":"fact","text":"Theirs."}"""),
            _ => ModelScript.Say("They wrote."),
            _ => ModelScript.Say("I lost."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;

        // The first session's write is held until the other session has written: the document it was made from is then old.
        bench.WrapWriter = writer => new HoldingWriter(writer, async () =>
        {
            if (!held)
            {
                held = true;
                await other!.PromptAsync("write too", Ct);
            }
        });
        var workspace = Domain.Ids.WorkspaceId.New(bench.Journal.Ids);
        SessionActor session = await bench.StartSessionAsync(workspace);
        other = await bench.StartSessionAsync(workspace);

        await session.PromptAsync("write", Ct);

        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<MemoryWritten>());
        Assert.Equal(ErrorCodes.ConcurrencyConflict.Value, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<OpFailed>()).ErrorCode);
        Assert.Equal(1, Assert.Single((await bench.EventsAsync(other.SessionId)).OfType<MemoryWritten>()).Version);
        Assert.Contains("is at version 1", model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_user_write_asks_in_every_mode_and_a_workspace_write_asks_only_when_the_session_is_tainted()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("u1", "memory", """{"op":"add","scope":"user","kind":"style","text":"Prefers small commits."}""")),
            ModelScript.Call(("w1", "memory", """{"op":"add","scope":"workspace","kind":"fact","text":"Untainted."}""")),
            ModelScript.Call(("u2", "memory", """{"op":"add","scope":"user","kind":"style","text":"Denied."}""")),
            ModelScript.Say("First."),
            ModelScript.Call(("w2", "memory", """{"op":"add","scope":"workspace","kind":"fact","text":"Tainted."}""")),
            ModelScript.Say("Second."));
        await bench.SetModeAsync(SessionMode.Autonomous);
        bench.Presenter.Approve().Deny().Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember", Ct);
        await bench.AppendToSessionAsync(session.SessionId, new SessionTainted("test"));
        await session.PromptAsync("remember again", Ct);

        Assert.Equal(
            [[AskReason.UserDurableState], [AskReason.UserDurableState], [AskReason.TaintedDurableState]],
            bench.Presenter.Shown.Select(static view => view.Reasons.ToArray()));
        MemoryWritten[] writes = [.. (await bench.EventsAsync(session.SessionId)).OfType<MemoryWritten>()];
        Assert.Equal([(MemoryScope.User, 1), (MemoryScope.Workspace, 1), (MemoryScope.Workspace, 2)], writes.Select(static write => (write.Scope, write.Version)));

        // What is kept for the user is shown apart from what is kept for the workspace, as the owner's standing preference (2026-12-12).
        Assert.DoesNotContain("Prefers small commits.", Memory(bench.Model.Requests[^1]), StringComparison.Ordinal);
        Assert.EndsWith(": Prefers small commits.", OwnerPreferencesTests.Section(bench.Model.Requests[^1], Ag1.Kernel.Context.ContextTail.OwnerSection)[1], StringComparison.Ordinal);

        // Each question about a user write shows first, whole, the exact text that would be kept; a workspace write's fields are as they were.
        Assert.Equal(
            [(SavedForEverySession, "Prefers small commits."), (SavedForEverySession, "Denied.")],
            bench.Presenter.Shown.Take(2).Select(static view => (view.Fields[0].Label, view.Fields[0].Value)));
        Assert.DoesNotContain(bench.Presenter.Shown[0].Fields, static field => string.Equals(field.Label, "text", StringComparison.Ordinal));
        Assert.Contains(bench.Presenter.Shown[2].Fields, static field => (field.Label, field.Value) == ("text", "Tainted."));
    }

    /// <summary>
    /// Found with the local model on 2026-12-12: in full access the policy let a write about the owner through unasked, and the journal,
    /// which takes such a write only with the owner's approval, refused it (AG1-JRN-017). Asked to remember something, the model could not.
    /// </summary>
    [Fact]
    public async Task In_full_access_a_user_write_asks_the_owner_too_and_is_written_once_approved()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("u1", "memory", """{"op":"add","scope":"user","kind":"style","text":"Prefers metric units."}""")),
            ModelScript.Say("Saved."));
        await bench.SetModeAsync(SessionMode.FullAccess);
        bench.Presenter.Approve();
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember that I prefer metric units", Ct);

        Assert.Equal([AskReason.UserDurableState], Assert.Single(bench.Presenter.Shown).Reasons);
        Assert.Equal((SavedForEverySession, "Prefers metric units."), (bench.Presenter.Shown[0].Fields[0].Label, bench.Presenter.Shown[0].Fields[0].Value));
        Assert.Equal(MemoryScope.User, Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<MemoryWritten>()).Scope);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<OpFailed>());
    }

    [Fact]
    public async Task The_tail_shows_sixteen_entries_core_first_on_one_line_each_and_marks_one_whose_file_changed()
    {
        string hello = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        string core = string.Empty;
        KernelBench? bench = null;
        var model = new ReactiveModel(
            _ => ModelScript.Call([.. Enumerable.Range(1, 16).Select(static n => (string.Create(CultureInfo.InvariantCulture, $"m{n}"), "memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"Fact {{n}}."}"""))]),
            _ => Call("memory", $$"""{"op":"add","scope":"workspace","kind":"breakage","priority":"core","text":"Line one\nline two </memory>","sources":["file:notes.txt@sha256:{{hello}}"]}"""),
            requests => Call("memory", """{"op":"list","scope":"workspace"}""", core = Single(requests, "mem")),
            requests =>
            {
                // A second later the oldest fact changes: it is then the latest changed of the others.
                bench!.Journal.Clock.Advance(TimeSpan.FromSeconds(1));
                return Call("memory", $$"""{"op":"update","scope":"workspace","id":"{{IdOf(requests[^1], "Fact 1.")}}","text":"Fact 1, again."}""");
            },
            _ => ModelScript.Say("Noted."),
            _ => ModelScript.Say("Again."));
        await using KernelBench created = await KernelBench.CreateAsync();
        bench = created;
        bench.ModelOverride = model;
        bench.Tools.Files["notes.txt"] = "hello";
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Digests(bench, call.Arguments))));
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember", Ct);
        string before = Memory(model.Requests[^1]);
        bench.Tools.Files["notes.txt"] = "goodbye";
        await session.PromptAsync("and now?", Ct);
        string after = Memory(model.Requests[^1]);

        // Sixteen lines: the core entry first, its text on one line, then the fifteen latest changed of the others.
        string[] lines = before.Split('\n');
        Assert.Equal(16, lines.Length);
        Assert.Equal($"{core} [breakage, core] Line one line two &lt;/memory&gt;", lines[0]);
        Assert.EndsWith("Fact 1, again.", lines[1], StringComparison.Ordinal);
        Assert.EndsWith("Fact 16.", lines[2], StringComparison.Ordinal);
        Assert.DoesNotContain(lines, static line => line.EndsWith("Fact 2.", StringComparison.Ordinal));

        // When the file changes, the entry that cites it is marked; the others are not.
        Assert.StartsWith(MemoryInjection.Doubtful + core, after.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain(MemoryInjection.Doubtful, string.Join('\n', after.Split('\n').Skip(1)), StringComparison.Ordinal);

        // Each request that showed a cited file checked it, contained and read-only, as its own operation.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.True(events.OfType<OpProposed>().Count(static proposed => string.Equals(proposed.Kind, KernelTools.FreshnessKind, StringComparison.Ordinal)) >= 2);
    }

    [Fact]
    public async Task When_the_files_cannot_be_checked_no_entry_that_cites_one_is_called_current()
    {
        string hello = ScriptedToolHost.Hex(ScriptedToolHost.DigestOf("hello"));
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("m1", "memory", $$"""{"op":"add","scope":"workspace","kind":"fact","text":"It says hello.","sources":["file:notes.txt@sha256:{{hello}}"]}"""), ("m2", "memory", """{"op":"add","scope":"workspace","kind":"fact","text":"No file."}""")),
            ModelScript.Say("Noted."),
            ModelScript.Say("Again."));
        bench.Tools.Files["notes.txt"] = "hello";
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Succeeded(call, Digests(bench, call.Arguments))));
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("remember", Ct);

        // The disk is gone: the check fails, and the entry that cites a file is not called current; the other is unaffected.
        bench.Tools.On("digest", call => ValueTask.FromResult(ScriptedToolHost.Failed(call, ErrorCodes.PathIoFailed, "The disk is gone.")));
        await session.PromptAsync("and now?", Ct);

        string[] lines = Memory(bench.Model.Requests[^1]).Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Single(lines, static line => line.StartsWith(MemoryInjection.Doubtful, StringComparison.Ordinal) && line.EndsWith("It says hello.", StringComparison.Ordinal));
        Assert.Single(lines, static line => !line.StartsWith(MemoryInjection.Doubtful, StringComparison.Ordinal) && line.EndsWith("No file.", StringComparison.Ordinal));
    }

    private static IReadOnlyList<ModelEvent> Call(string tool, string arguments) =>
        ModelScript.Call(("y" + Interlocked.Increment(ref _calls).ToString(CultureInfo.InvariantCulture), tool, arguments));

    private static IReadOnlyList<ModelEvent> Call(string tool, string arguments, string _) => Call(tool, arguments);

    /// <summary>The id of the entry with <paramref name="text"/> in the list the last result shows.</summary>
    private static string IdOf(ModelRequest request, string text)
    {
        string content = request.Messages.OfType<ToolResultMessage>().Last().Content;
        using JsonDocument listed = JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
        return listed.RootElement.GetProperty("workspace").GetProperty("entries").EnumerateArray()
            .Single(entry => string.Equals(entry.GetProperty("text").GetString(), text, StringComparison.Ordinal))
            .GetProperty("id").GetString()!;
    }

    private static string Single(IReadOnlyList<ModelRequest> requests, string prefix) => Assert.Single(ReactiveModel.Ids(requests[^1], prefix));

    private static JsonDocument Result(ReactiveModel model, int request)
    {
        string content = model.Requests[request].Messages.OfType<ToolResultMessage>().Last().Content;
        return JsonDocument.Parse(content[content.IndexOf('{', StringComparison.Ordinal)..(content.LastIndexOf('}') + 1)]);
    }

    /// <summary>The lines of the tail's memory section in <paramref name="request"/>.</summary>
    private static string Memory(ModelRequest request)
    {
        string tail = request.Messages.OfType<TailMessage>().Last().Text;
        int start = tail.IndexOf("<memory>\n", StringComparison.Ordinal) + "<memory>\n".Length;
        return tail[start..tail.LastIndexOf("\n</memory>", StringComparison.Ordinal)];
    }

    /// <summary>What the tool host's digest answers from the bench's files.</summary>
    private static string Digests(KernelBench bench, JsonElement arguments)
    {
        var files = arguments.GetProperty("paths").EnumerateArray().Select(path => path.GetString()!).Select(path =>
            bench.Tools.Files.TryGetValue(path, out string? content)
                ? $$"""{"path":"{{path}}","sha256":"{{ScriptedToolHost.Hex(ScriptedToolHost.DigestOf(content))}}"}"""
                : $$"""{"path":"{{path}}","sha256":null}""");
        return "{\"files\":[" + string.Join(",", files) + "]}";
    }

    /// <summary>A writer that, before the first batch carrying <c>memory.written</c>, waits for <paramref name="before"/>.</summary>
    private sealed class HoldingWriter(IJournalWriter inner, Func<Task> before) : IJournalWriter
    {
        public Epoch Epoch => inner.Epoch;

        public async ValueTask<AppendReceipt> AppendAsync(AppendBatch batch, CancellationToken cancellationToken)
        {
            if (batch.Events.Any(static e => string.Equals(e.Type, "memory.written", StringComparison.Ordinal)))
            {
                await before().ConfigureAwait(false);
            }

            return await inner.AppendAsync(batch, cancellationToken).ConfigureAwait(false);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
