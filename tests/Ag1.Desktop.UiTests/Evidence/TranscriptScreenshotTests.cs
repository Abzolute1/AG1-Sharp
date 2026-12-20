using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Design;
using Ag1.Desktop.UiTests.Support;
using Ag1.Testing;
using Ag1.Testing.Models;
using Windows.Win32.UI.Accessibility;

namespace Ag1.Desktop.UiTests.Evidence;

/// <summary>
/// The visual evidence of v11 stage B, the transcript: a long Markdown answer with a table, lists, code and links; a turn's work
/// log folded and open, with the change it made as an inline diff; a plan typeset as a section; turns that failed or ran out of
/// tokens; a turn still running; and a session of 200 turns read back and scrolled to its middle. Every step goes through UI
/// Automation in an unseen window; nothing types, presses a key or shows a window. The captures are kept in <c>artifacts/ui/P6</c>.
/// </summary>
[Collection(SerialTiming.Name)]
public sealed class TranscriptScreenshotTests
{
    private const string Answer = """
        ## Sorting the notes

        The twelve notes are sorted **newest first**, and the summary is at the top of `NOTES.md`. Three notes had no date, so they sit at the end under *Undated* rather than in a ~~guessed~~ position.

        ### What changed

        1. Read both files and found the dated headings.
        2. Moved each note under its date:
           - `2026-11-28` and `2026-11-27` kept their order
           - the undated ones went to the end, as written
        3. Wrote the five-line summary.

        - [x] Sort by date
        - [x] Summary on top
        - [ ] Run the tests

        | File | Notes | Lines |
        |:-----|------:|:-----:|
        | `NOTES.md` | 12 | +14 −5 |
        | `notes/2026-11.md` | 4 | +4 −0 |

        ```csharp
        // Sorts the notes, newest first; an undated note goes last.
        public static IReadOnlyList<Note> Sort(IEnumerable<Note> notes) =>
            [.. notes.OrderByDescending(static note => note.Date ?? DateOnly.MinValue)];
        ```

        > The undated notes keep the order they were written in.

        ---

        The table follows the [GitHub spec](https://github.github.com/gfm/#tables-extension-), and https://spec.commonmark.org/0.31.2/ has the rest.
        """;

    private const string Notes = "# Notes\n\n## 2026-11-27\n- buy paint for the hall\n\n## 2026-11-28\n- call the plumber (no date??)\n";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_long_Markdown_answer_is_drawn_with_its_table_lists_code_and_links()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(DesktopHost.ThinkingAnswer("The notes are sorted; I should say what moved and show the sort.", Answer)));
        await host.PromptAsync(session, "Sort the notes by date and put a five-line summary on top.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await UntilAsync(app, static visible => visible.Any(static element => element.Name.StartsWith("csharp code: ", StringComparison.Ordinal)), "the code block");
        Keep(app, "desktop-graphite-transcript-markdown-end");

        ScrollTo(await app.ElementAsync("conversation.scroll", Ct), 0);
        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal)), "the prompt", Ct);
        Keep(app, "desktop-graphite-transcript-markdown-top");
    }

    [Fact]
    public async Task A_long_Markdown_answer_is_drawn_in_Light()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(ModelScript.Say(Answer)));
        await host.PromptAsync(session, "Sort the notes by date and put a five-line summary on top.");
        Choose(host.Options.DataDirectory, nameof(ThemeChoice.Light));
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => element.Name.StartsWith("csharp code: ", StringComparison.Ordinal)), "the code block", Ct);
        Keep(app, "desktop-light-transcript-markdown");
    }

    [Fact]
    public async Task A_turns_work_log_is_drawn_folded_and_open_and_its_change_as_an_inline_diff()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string edit = $$"""{"path":"NOTES.md","expectedSha256":"{{Sha256(Notes)}}","edits":[{"oldText":"## 2026-11-27\n- buy paint for the hall\n\n## 2026-11-28\n- call the plumber (no date??)\n","newText":"## Summary\nTwo notes, newest first. None is undated.\n\n## 2026-11-28\n- Call the plumber about the upstairs tap\n\n## 2026-11-27\n- Buy paint for the hall\n"}]}""";
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            [new TextDelta("I'll look at the notes first."), .. ModelScript.Call(("c1", "ls", "{}"), ("c2", "read", """{"path":"NOTES.md"}"""), ("c3", "grep", """{"pattern":"^## \\d{4}"}"""), ("c4", "shell", """{"command":"Get-ChildItem -Name"}"""))],
            [new TextDelta("Two dated notes, in the wrong order. Sorting them and adding the summary."), .. ModelScript.Call(("c5", "edit", edit), ("c6", "write", """{"path":"notes/2026-11.md","content":"# November\n\n- 2026-11-28: plumber\n- 2026-11-27: paint\n","expectedSha256":"absent"}"""))],
            ModelScript.Say("The notes are sorted newest first, and the summary is at the top of `NOTES.md`. November's notes have a file of their own.")));
        await File.WriteAllTextAsync(Path.Combine(host.WorkspaceOf(session), "NOTES.md"), Notes, Ct);
        await host.SetModeAsync("autonomous");
        await host.PromptAsync(session, "Sort the notes by date and put a short summary on top.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        IReadOnlyList<Element> shown = await app.UntilAsync(static visible => visible.Count(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal)) == 2, "the two groups of work", Ct);
        ScrollTo(await app.ElementAsync("conversation.scroll", Ct), 0);
        Keep(app, "desktop-graphite-transcript-work-folded");

        foreach (Element work in shown.Where(static element => element.AutomationId.StartsWith("conversation.work.trn_", StringComparison.Ordinal)))
        {
            work.Invoke();
        }

        await app.UntilAsync(static visible => visible.Count(static element => element.AutomationId.StartsWith("conversation.call.trn_", StringComparison.Ordinal)) >= 5, "the calls", Ct);
        ScrollTo(await app.ElementAsync("conversation.scroll", Ct), 0);
        Keep(app, "desktop-graphite-transcript-work-open");

        ScrollTo(await app.ElementAsync("conversation.scroll", Ct), 100);
        // The diff belongs to its edit row. Open it and require both sides of the change.
        IReadOnlyList<Element> rows = await app.UntilAsync(static visible => visible.Any(IsEdit), "the edit row", Ct);
        Assert.Single(rows, IsEdit).Invoke();
        ScrollTo(await app.ElementAsync("conversation.scroll", Ct), 100);
        await app.UntilAsync(static visible =>
            visible.Any(static element => string.Equals(element.Name, "Removed: - buy paint for the hall", StringComparison.Ordinal))
            && visible.Any(static element => string.Equals(element.Name, "Added: - Buy paint for the hall", StringComparison.Ordinal)),
            "the removed and added lines of the edit", Ct);
        Keep(app, "desktop-graphite-transcript-diff");

        static bool IsEdit(Element element) =>
            element.AutomationId.StartsWith("conversation.call.trn_", StringComparison.Ordinal)
            && element.AutomationId.EndsWith(".c5", StringComparison.Ordinal)
            && element.Name.StartsWith("Edited NOTES.md", StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_plan_is_typeset_as_a_section_of_the_transcript()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        await host.ApproveEverythingAsync();
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            [new TextDelta("There are twelve notes across two files. Three have no date, so I'd keep them at the end under “Undated” rather than guess. Here is what I'd do."), .. ModelScript.Call(("p1", "submit_plan", """{"title":"Tidy the notes","steps":["Sort the twelve notes by date, newest first.","Keep the three undated notes at the end, under “Undated”.","Write a five-line summary at the top of `NOTES.md`."],"risks":["A note could be lost while moving."],"verification":["Count the notes before and after."]}"""))],
            // This plan is still in progress. Supply the three text-only follow-ups at which the goal driver yields.
            ModelScript.Say("Planned."),
            ModelScript.Say("Nine notes have dates."),
            ModelScript.Say("Three will go under Undated."),
            ModelScript.Say("I’ll check that all twelve are still there.")));
        await host.StartGoalAsync(session, "Tidy the notes", planFirst: true);
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.plan.trn_", StringComparison.Ordinal)), "the plan", Ct);
        Keep(app, "desktop-graphite-transcript-plan");
    }

    [Fact]
    public async Task Turns_that_failed_or_reached_their_limit_say_so_in_neutral_words()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            ModelScript.End(StopReason.MaxTokens, "The notes are long, so here is the start of the summary: twelve notes, newest first, three of them undated and")));
        await host.PromptAsync(session, "Summarise every note in one paragraph.");
        await host.PromptAsync(session, "Go on.");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();

        await app.UntilAsync(static visible => visible.Count(static element => element.AutomationId.StartsWith("conversation.outcome.trn_", StringComparison.Ordinal)) == 2, "both outcomes", Ct);
        Keep(app, "desktop-graphite-transcript-failed");
    }

    [Fact]
    public async Task A_running_turn_keeps_its_work_open_and_says_what_runs()
    {
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script(
            [new TextDelta("Running the tests while I read the notes."), .. ModelScript.Call(("c1", "read", """{"path":"NOTES.md"}"""))],
            ModelScript.Call(("c2", "shell", """{"command":"Start-Sleep -Seconds 300"}""")),
            ModelScript.Say("Unused.")));
        await File.WriteAllTextAsync(Path.Combine(host.WorkspaceOf(session), "NOTES.md"), Notes, Ct);
        await host.SetModeAsync("autonomous");
        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        await app.UntilAsync(static visible => visible.Any(static element => string.Equals(element.AutomationId, "conversation.empty", StringComparison.Ordinal)), "the empty session", Ct);

        Task running = host.PromptAsync(session, "Run the tests and check the notes.");
        // The live caption describes an unrecognised command without exposing the argument list.
        await UntilAsync(app, static visible => visible.Any(static element => element.Name.StartsWith("Running a command", StringComparison.Ordinal)
            && !element.Name.Contains("Start-Sleep", StringComparison.Ordinal)), "the running line");

        // The ring turns and the time counts, so the window never stands still: it is taken as it is.
        Keep(app, "desktop-graphite-transcript-running", settled: false);
        _ = running.ContinueWith(static ended => ended.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    [Fact]
    public async Task A_session_of_200_turns_is_read_back_and_drawn_scrolled_to_its_middle()
    {
        const int Count = 200;
        await using DesktopHost host = await DesktopHost.StartAsync(Ct);
        string session = await host.CreateSessionAsync(DesktopHost.Script([.. Enumerable.Range(1, Count).Select(static index => ModelScript.Say(Said(index)))]));
        for (int index = 1; index <= Count; index++)
        {
            await host.PromptAsync(session, string.Create(CultureInfo.InvariantCulture, $"Question {index}: what does note {index} say?"));
        }

        await using DesktopApp app = await DesktopApp.LaunchAsync(host.Options.DataDirectory, Ct);
        (await app.ElementAsync("sidebar.session." + session, Ct)).Select();
        for (int page = 1; page < Count / 20; page++)
        {
            IUIAutomationElement earlier = await app.Uia.UntilAsync(() => ById(app, "conversation.earlier"), TimeSpan.FromSeconds(30), "the offer of earlier turns", Ct);
            ((IUIAutomationScrollItemPattern)earlier.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollItemPatternId)).ScrollIntoView();
            int first = Count - (20 * (page + 1)) + 1;
            Element.Of(earlier).Invoke();

            // The reader's place is kept as the earlier turns arrive above it; they are read by scrolling up to them.
            await app.Uia.UntilAsync(
                () =>
                {
                    ScrollTo(Element.Of(ById(app, "conversation.scroll")!), 0);
                    return ById(app, "conversation.scroll")?.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_NamePropertyId, string.Create(CultureInfo.InvariantCulture, $"Question {first}: what does note {first} say?")));
                },
                TimeSpan.FromSeconds(30),
                "page " + page.ToString(CultureInfo.InvariantCulture),
                Ct);
        }

        ScrollTo(await app.ElementAsync("conversation.scroll", Ct), 50);
        await app.UntilAsync(static visible => visible.Any(static element => element.AutomationId.StartsWith("conversation.prompt.", StringComparison.Ordinal)), "turns in view", Ct);
        Keep(app, "desktop-graphite-transcript-200-middle");
    }

    private static string Said(int index) => (index % 4) switch
    {
        0 => string.Create(CultureInfo.InvariantCulture, $"Note {index} is a list:\n\n- the paint for the hall\n- the plumber, about the upstairs tap"),
        1 => string.Create(CultureInfo.InvariantCulture, $"Note {index} says to call the plumber about the upstairs tap. It has no date, so it sits under **Undated**."),
        2 => string.Create(CultureInfo.InvariantCulture, $"Note {index} names a file: `notes/2026-11.md`, which holds November's notes, newest first."),
        _ => string.Create(CultureInfo.InvariantCulture, $"Note {index} is short.\n\nIt says only: buy paint for the hall."),
    };

    /// <summary>Waits as <see cref="DesktopApp.UntilAsync"/> does; on a timeout it keeps what the window drew and its tree, to say why.</summary>
    private static async Task UntilAsync(DesktopApp app, Func<IReadOnlyList<Element>, bool> holds, string what)
    {
        try
        {
            await app.UntilAsync(holds, what, Ct);
        }
        catch (TimeoutException)
        {
            Keep(app, "failed-" + what.Replace(' ', '-'), settled: false);
            await File.WriteAllLinesAsync(
                Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "P6", "failed-" + what.Replace(' ', '-') + ".txt"),
                Element.Visible(app.Uia, app.Window).Select(static element => $"{element.ControlType} '{element.AutomationId}' '{element.Name}'"),
                Ct);
            throw;
        }
    }

    private static string Sha256(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void Choose(string dataDirectory, string theme)
    {
        string file = DisplayPreferences.FileIn(dataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "theme=" + theme + "\n");
    }

    /// <summary>Scrolls <paramref name="view"/> to <paramref name="percent"/> of its height, as a person would.</summary>
    private static void ScrollTo(Element view, double percent)
    {
        var scroll = (IUIAutomationScrollPattern)view.Native.GetCurrentPattern(UIA_PATTERN_ID.UIA_ScrollPatternId);
        if (scroll.CurrentVerticallyScrollable)
        {
            scroll.SetScrollPercent(-1, percent);
        }
    }

    private static IUIAutomationElement? ById(DesktopApp app, string automationId) =>
        app.Window.FindFirst(TreeScope.TreeScope_Descendants, app.Uia.Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_AutomationIdPropertyId, automationId));

    private static void Keep(DesktopApp app, string name, bool settled = true)
    {
        WindowCapture capture = settled ? WindowCapture.Settled(app.Window.CurrentNativeWindowHandle, TimeSpan.FromMilliseconds(400)) : WindowCapture.Of(app.Window.CurrentNativeWindowHandle);
        string directory = Path.Combine(RepositoryPaths.Root, "artifacts", "ui", "P6");
        Directory.CreateDirectory(directory);
        capture.Save(Path.Combine(directory, name + ".png"));
        Assert.True(capture.Colours > 16, $"The window drew {capture.Colours} colours.");
    }
}
