using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;
using Ag1.Testing;
using Ag1.Tools.Catalog;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Why a model left the state tools unused, read as a model reads them (context pass 2B): each description began with its mechanics and
/// never said when to use the tool or what the model gets for it; the prompt put the rule after the goal's; and nothing in view showed a
/// list paying off. Each state tool now says first where it shows and why that matters, in fewer words; the prompt says when; and the
/// tail's todo section shows progress, or one line on what a list gives once a turn has run a few requests without one.
/// </summary>
public sealed class StateToolWordsTests
{
    private static readonly Dictionary<string, string> Shown = new(StringComparer.Ordinal)
    {
        ["todo"] = "<todo>",
        ["task_state"] = "<task_state>",
        ["memory"] = "<memory>",
        ["episode"] = "<episodes>",
    };

    /// <summary>
    /// Since row D-P8-102 each state tool's first words say when it matters, or what it is apart from its neighbours, before its
    /// mechanics; the section it shows in follows within its first two sentences.
    /// </summary>
    [Fact]
    public void Each_state_tool_says_first_when_it_matters_and_where_it_shows_and_stays_short()
    {
        IReadOnlyList<ToolCatalogEntry> entries = ToolCatalog.CreateDefault().Entries;
        foreach ((string tool, string section) in Shown)
        {
            string description = entries.Single(entry => string.Equals(entry.Name, tool, StringComparison.Ordinal)).Description;
            int second = description.IndexOf(". ", description.IndexOf(". ", StringComparison.Ordinal) + 2, StringComparison.Ordinal);
            string opening = description[..(second < 0 ? description.Length : second)];
            Assert.Contains(section, opening, StringComparison.Ordinal);
            Assert.DoesNotContain("op ", description[..description.IndexOf(". ", StringComparison.Ordinal)], StringComparison.Ordinal);
            Assert.InRange(description.Length, 1, 600);
        }

        string todo = entries.Single(static entry => string.Equals(entry.Name, "todo", StringComparison.Ordinal)).Description;
        Assert.StartsWith("For work of several steps; skip it for a question or a one-step task.", todo, StringComparison.Ordinal);
        Assert.StartsWith("For what later sessions should know", entries.Single(static entry => string.Equals(entry.Name, "memory", StringComparison.Ordinal)).Description, StringComparison.Ordinal);

        // The artifact tool reads any part in one call by lines.
        Assert.Contains("lines", entries.Single(static entry => string.Equals(entry.Name, "artifact", StringComparison.Ordinal)).Description, StringComparison.Ordinal);
    }

    /// <summary>
    /// The prompt says once that a simple request needs no bookkeeping, before anything about lists, and no line of it makes a state tool
    /// sound required (row D-P8-102): it names what is never shortened and what the list and memory are for.
    /// </summary>
    [Fact]
    public void The_prompt_says_a_simple_request_needs_no_bookkeeping_and_what_is_never_shortened()
    {
        string state = SystemPrompt.Text[SystemPrompt.Text.IndexOf("Working state", StringComparison.Ordinal)..SystemPrompt.Text.IndexOf("Tool results", StringComparison.Ordinal)];

        Assert.Contains("A question or a one-step task needs no bookkeeping", state, StringComparison.Ordinal);
        Assert.Equal(SystemPrompt.Text.IndexOf("no bookkeeping", StringComparison.Ordinal), SystemPrompt.Text.LastIndexOf("no bookkeeping", StringComparison.Ordinal));
        Assert.True(state.IndexOf("no bookkeeping", StringComparison.Ordinal) < state.IndexOf("todo", StringComparison.Ordinal), "the plain case comes first");
        Assert.Contains("the todo list and memory are not", state, StringComparison.Ordinal);
        Assert.Contains("artifact reads any part in one call", state, StringComparison.Ordinal);
        foreach (string pushes in (string[])["before you start", "task_state", "episode", "submit_plan", "complete", "must", "always"])
        {
            Assert.DoesNotContain(pushes, state, StringComparison.Ordinal);
        }

        Assert.True(state.Split('\n').Count(static line => line.TrimStart().StartsWith("- ", StringComparison.Ordinal)) <= 6);
    }

    [Fact]
    public void The_todo_section_shows_progress_and_once_a_turn_runs_on_without_a_list_one_line_on_what_it_gives()
    {
        var ids = new SequentialIdSource();
        var empty = new CognitionRecord();
        Assert.Empty(TailProjections.Todos(empty, 1));
        Assert.Empty(TailProjections.Todos(empty, TailProjections.PlanAfter - 1));
        Assert.Contains("stays in view when older messages are shortened", Assert.Single(TailProjections.Todos(empty, TailProjections.PlanAfter)), StringComparison.Ordinal);

        var listed = new CognitionRecord();
        TodoItemId first = TodoItemId.New(ids);
        listed.Apply(new TodoAdded(first, "Read the notes.", 0));
        listed.Apply(new TodoAdded(TodoItemId.New(ids), "Write the summary.", 1));
        listed.Apply(new TodoAdded(TodoItemId.New(ids), "Check it.", 2));
        Assert.Equal(3, TailProjections.Todos(listed, 9).Count);
        listed.Apply(new TodoUpdated(first, Status: TodoStatus.Done));

        IReadOnlyList<string> lines = TailProjections.Todos(listed, 9);
        Assert.Equal("done 1 of 3", lines[0]);
        Assert.Equal(3, lines.Count);
    }
}
