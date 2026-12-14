using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context;
using Ag1.Kernel.Memory;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Context;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The owner's standing preferences (owner memory of 2026-12-12): every active entry of the memory about the owner reaches the model at
/// every request, as the provider receives it: in a chat turn, in a goal's turns, after a compaction, and with more workspace entries than
/// the workspace's sixteen places. They stand in a section of their own, after a lead line that says they are the owner's instructions,
/// never in competition with the workspace's entries.
/// </summary>
public sealed class OwnerPreferencesTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_chat_turn_gives_every_owner_entry_under_the_lead_and_the_workspace_keeps_its_sixteen_places()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Noted."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        WorkspaceId workspace = WorkspaceId.New(bench.Journal.Ids);
        OwnerMemory memory = Owner(bench);
        await memory.AddAsync(new MemoryAddBody("Answer in British English."), Ct);
        await memory.AddAsync(new MemoryAddBody("Never run git push."), Ct);
        for (int n = 1; n <= 20; n++)
        {
            await memory.AddAsync(new MemoryAddBody(string.Create(CultureInfo.InvariantCulture, $"Workspace fact {n}."), workspace, Core: n == 1), Ct);
        }

        SessionActor session = await bench.StartSessionAsync(workspace);
        await session.PromptAsync("hello", Ct);

        string[] owner = Section(model.Requests[^1], ContextTail.OwnerSection);
        Assert.Equal(MemoryInjection.OwnerLead, owner[0]);
        Assert.Equal(3, owner.Length);
        Assert.Single(owner, static line => line.EndsWith(": Answer in British English.", StringComparison.Ordinal) && line.StartsWith("mem_", StringComparison.Ordinal));
        Assert.Single(owner, static line => line.EndsWith(": Never run git push.", StringComparison.Ordinal));

        // The workspace's sixteen: its core entry first, none of them the owner's.
        string[] workspaceLines = Section(model.Requests[^1], "memory");
        Assert.Equal(MemoryInjection.Shown, workspaceLines.Length);
        Assert.EndsWith("[fact, core] Workspace fact 1.", workspaceLines[0], StringComparison.Ordinal);
        Assert.All(workspaceLines, static line => Assert.Contains("Workspace fact", line, StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_archived_or_deleted_owner_entry_is_not_given_and_an_edit_is_given_as_edited()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("One."), _ => ModelScript.Say("Two."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        OwnerMemory memory = Owner(bench);
        string kept = (await memory.AddAsync(new MemoryAddBody("Use tabs."), Ct)).Changed!;
        string archived = (await memory.AddAsync(new MemoryAddBody("Write long answers."), Ct)).Changed!;
        string deleted = (await memory.AddAsync(new MemoryAddBody("Call me Sam."), Ct)).Changed!;
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("first", Ct);
        Assert.Equal(4, Section(model.Requests[^1], ContextTail.OwnerSection).Length);

        await memory.EditAsync(new MemoryEditBody(kept, "Use four spaces, never tabs."), Ct);
        await memory.ArchiveAsync(new MemoryRefBody(archived), restore: false, Ct);
        await memory.DeleteAsync(new MemoryRefBody(deleted), Ct);
        await session.PromptAsync("second", Ct);

        Assert.Equal([MemoryInjection.OwnerLead, kept + ": Use four spaces, never tabs."], Section(model.Requests[^1], ContextTail.OwnerSection));
    }

    [Fact]
    public async Task A_goal_turn_gives_the_owner_entries()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Working on it."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        await bench.SetModeAsync(Domain.Policy.SessionMode.Autonomous);
        await Owner(bench).AddAsync(new MemoryAddBody("Keep commits small."), Ct);
        SessionActor session = await bench.StartSessionAsync();

        await session.StartGoalAsync(new Ag1.Kernel.Goals.GoalSpec("Tidy the notes", [], GoalMode.Direct), Ct);

        Assert.NotEmpty((await bench.EventsAsync(session.SessionId)).OfType<GoalStarted>());
        Assert.NotEmpty(model.Requests);
        Assert.All(model.Requests, static request => Assert.Contains(": Keep commits small.", string.Join('\n', Section(request, ContextTail.OwnerSection)), StringComparison.Ordinal));
    }

    [Fact]
    public async Task After_a_compaction_the_owner_entries_are_still_given()
    {
        var model = new CompactingModel((_, _) => CompactionTests.Summary("Read the four files."), [.. CompactionTests.Reads("a.txt", "b.txt", "c.txt", "d.txt"), _ => ModelScript.Say("Done.")]);
        await using KernelBench bench = await CompactionTests.BenchAsync(model);
        bench.Options = bench.Options with { Provider = Domain.Providers.ProviderProfile.LocalDefault with { Id = "summarising" } };
        await Owner(bench).AddAsync(new MemoryAddBody("Explain each change in one sentence."), Ct);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Read the files.", Ct);

        Assert.NotEmpty((await bench.EventsAsync(session.SessionId)).OfType<CompactionActivated>());
        Assert.Contains(model.Requests[^1].Messages.OfType<UserMessage>(), static message => message.Text.Contains("objective: Read the four files.", StringComparison.Ordinal));
        Assert.Equal(MemoryInjection.OwnerLead, Section(model.Requests[^1], ContextTail.OwnerSection)[0]);
        Assert.EndsWith(": Explain each change in one sentence.", Section(model.Requests[^1], ContextTail.OwnerSection)[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_nothing_kept_about_the_owner_there_is_no_section()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Hi."));
        await using KernelBench bench = await KernelBench.CreateAsync();
        bench.ModelOverride = model;
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("hello", Ct);

        Assert.DoesNotContain("<" + ContextTail.OwnerSection + ">", model.Requests[^1].Messages.OfType<TailMessage>().Last().Text, StringComparison.Ordinal);
    }

    internal static OwnerMemory Owner(KernelBench bench) => new(bench.Writer, bench.Reader, bench.Writer.Blobs, bench.Journal.Clock, bench.Journal.Ids);

    /// <summary>The lines of the tail's section <paramref name="name"/> in <paramref name="request"/>; none when it has no such section.</summary>
    internal static string[] Section(ModelRequest request, string name)
    {
        string tail = request.Messages.OfType<TailMessage>().Last().Text;
        int start = tail.IndexOf("<" + name + ">\n", StringComparison.Ordinal);
        if (start < 0)
        {
            return [];
        }

        start += name.Length + 3;
        return tail[start..tail.IndexOf("\n</" + name + ">", start, StringComparison.Ordinal)].Split('\n');
    }
}
