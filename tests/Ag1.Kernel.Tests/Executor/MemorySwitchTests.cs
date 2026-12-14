using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;
using Ag1.Kernel.Context;
using Ag1.Kernel.Memory;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The owner's switches in Settings, Memories (owner memory of 2026-12-12), as the Host gives them before each turn: with memories about
/// the owner off, no request carries <c>&lt;owner_preferences&gt;</c>, and it is back at the first turn after they are on again; with notes
/// about folders off, no request carries <c>&lt;memory&gt;</c>. A model's write to a scope that is off is refused with a plain sentence,
/// writes nothing and asks nobody; the entries are kept.
/// </summary>
public sealed class MemorySwitchTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_memories_about_the_owner_off_no_request_carries_them_and_they_are_back_when_on()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("On."), _ => ModelScript.Say("Off."), _ => ModelScript.Say("On again."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        var switches = new Switches { Options = bench.Options };
        bench.Configuration = switches;
        WorkspaceId workspace = WorkspaceId.New(bench.Journal.Ids);
        OwnerMemory memory = OwnerPreferencesTests.Owner(bench);
        await memory.AddAsync(new MemoryAddBody("Answer in British English."), Ct);
        await memory.AddAsync(new MemoryAddBody("Tests run with make test.", workspace), Ct);
        SessionActor session = await bench.StartSessionAsync(workspace);

        await session.PromptAsync("first", Ct);
        Assert.Equal(2, OwnerPreferencesTests.Section(model.Requests[^1], ContextTail.OwnerSection).Length);

        switches.Owner = false;
        await session.PromptAsync("second", Ct);
        string tail = model.Requests[^1].Messages.OfType<TailMessage>().Last().Text;
        Assert.DoesNotContain("<" + ContextTail.OwnerSection + ">", tail, StringComparison.Ordinal);
        Assert.DoesNotContain("British English", tail, StringComparison.Ordinal);
        Assert.Single(OwnerPreferencesTests.Section(model.Requests[^1], "memory"));

        switches.Owner = true;
        await session.PromptAsync("third", Ct);
        Assert.EndsWith(": Answer in British English.", OwnerPreferencesTests.Section(model.Requests[^1], ContextTail.OwnerSection)[1], StringComparison.Ordinal);
        Assert.Equal(2, (await memory.ListAsync(null, archived: true, Ct)).Entries.Count + (await memory.ListAsync(workspace, archived: true, Ct)).Entries.Count);
    }

    [Fact]
    public async Task With_notes_about_folders_off_no_request_carries_memory_and_the_owner_entries_stay()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Off."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        bench.Configuration = new Switches { Options = bench.Options, Folders = false };
        WorkspaceId workspace = WorkspaceId.New(bench.Journal.Ids);
        OwnerMemory memory = OwnerPreferencesTests.Owner(bench);
        await memory.AddAsync(new MemoryAddBody("Answer in British English."), Ct);
        await memory.AddAsync(new MemoryAddBody("Tests run with make test.", workspace), Ct);
        SessionActor session = await bench.StartSessionAsync(workspace);

        await session.PromptAsync("hello", Ct);

        Assert.Empty(OwnerPreferencesTests.Section(model.Requests[^1], "memory"));
        Assert.DoesNotContain("make test", model.Requests[^1].Messages.OfType<TailMessage>().Last().Text, StringComparison.Ordinal);
        Assert.Equal(2, OwnerPreferencesTests.Section(model.Requests[^1], ContextTail.OwnerSection).Length);
    }

    [Fact]
    public async Task A_models_write_to_a_memory_that_is_off_is_refused_plainly_writes_nothing_and_asks_nobody()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("u1", "memory", """{"op":"add","scope":"user","kind":"style","text":"Prefers small commits."}"""), ("w1", "memory", """{"op":"add","scope":"workspace","kind":"fact","text":"Builds with make."}""")),
            ModelScript.Say("Could not save."));
        bench.Configuration = new Switches { Options = bench.Options, Owner = false, Folders = false };
        await bench.SetModeAsync(SessionMode.Autonomous);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("remember that I prefer small commits", Ct);

        Assert.Empty(bench.Presenter.Shown);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Empty(events.OfType<MemoryWritten>());
        Assert.Equal(2, events.OfType<OpFailed>().Count());
        string[] results = [.. bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Select(static result => result.Content)];
        Assert.Single(results, static content => content.Contains(MemoryCalls.OwnerOff, StringComparison.Ordinal));
        Assert.Single(results, static content => content.Contains(MemoryCalls.FolderOff, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_list_is_answered_while_memories_are_off()
    {
        await using KernelBench bench = await KernelBench.CreateAsync(
            ModelScript.Call(("l1", "memory", """{"op":"list","scope":"user"}""")),
            ModelScript.Say("Listed."));
        bench.Configuration = new Switches { Options = bench.Options, Owner = false };
        await OwnerPreferencesTests.Owner(bench).AddAsync(new MemoryAddBody("Answer in British English."), Ct);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("what do you keep about me", Ct);

        Assert.Contains("Answer in British English.", bench.Model.Requests[^1].Messages.OfType<ToolResultMessage>().Last().Content, StringComparison.Ordinal);
    }

    /// <summary>The owner's switches as the Host reads them before each turn.</summary>
    private sealed class Switches : ISessionConfiguration
    {
        public KernelOptions? Options { get; set; }

        public bool Owner { get; set; } = true;

        public bool Folders { get; set; } = true;

        public ValueTask<KernelOptions> OptionsAsync(SessionId session, CancellationToken cancellationToken) =>
            ValueTask.FromResult(Options! with { OwnerMemory = Owner, FolderMemory = Folders });
    }
}
