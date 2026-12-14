using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Kernel.Turns;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Goals;

/// <summary>
/// A goal takes a whole specification (the owner, 2026-12-05, row D-P8-119: "The goal cannot start: an objective is 1 to 2000
/// characters" - "what, why?"). An objective has no length of its own: with the criteria it fits what really holds it, the first turn's
/// prompt and the journal's record, and a goal past that is refused with the reason and what to do. The first turn has the whole
/// statement as its prompt; the <c>&lt;goal&gt;</c> section of every request shows an objective of up to 2,000 characters whole and a
/// longer one's beginning, with one line naming the artifact that keeps all of it, which the model reads with <c>artifact</c> after any
/// pressure, a restart and a resume, and which the continuation prompt names too.
/// </summary>
public sealed partial class LongObjectiveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An objective of exactly <paramref name="length"/> characters, paragraphs of sentences, ending with a marker found nowhere else.</summary>
    private static string Objective(int length)
    {
        string end = string.Create(CultureInfo.InvariantCulture, $" The last words are END-OF-SPEC-{length}.");
        var text = new StringBuilder();
        for (int sentence = 1; text.Length < length; sentence++)
        {
            text.Append(CultureInfo.InvariantCulture, $"Requirement {sentence} says what the parser does with one more kind of input.").Append(sentence % 5 == 0 ? "\n\n" : " ");
        }

        return text.ToString(0, length - end.Length) + end;
    }

    private static string Tail(ModelRequest request) => request.Messages.OfType<TailMessage>().Last().Text;

    private static string Section(ModelRequest request)
    {
        string tail = Tail(request);
        int start = tail.IndexOf("<goal>", StringComparison.Ordinal);
        return tail[start..(tail.IndexOf("</goal>", StringComparison.Ordinal) + "</goal>".Length)];
    }

    [GeneratedRegex("is artifact (?<id>art_[0-9a-f]{32});", RegexOptions.None, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Named();

    private static async Task<(KernelBench Bench, SessionActor Session)> StartAsync(ReactiveModel model, CompilerOptions? context = null)
    {
        KernelBench bench = await KernelBench.CreateAsync();
        if (context is not null)
        {
            bench.Options = bench.Options with { Context = context };
        }

        await AutonomousAsync(bench, model, "dotnet.exe");
        return (bench, await bench.StartSessionAsync());
    }

    [Theory]
    [InlineData(2_001)]
    [InlineData(20_000)]
    [InlineData(50_000)]
    public async Task An_objective_past_the_old_maximum_starts_a_goal_whose_first_prompt_has_all_of_it_and_whose_section_shows_its_beginning(int length)
    {
        string objective = Objective(length);
        var model = new ReactiveModel(_ => ModelScript.Say("On it."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench _ = bench;

        TurnResult result = await session.StartGoalAsync(new GoalSpec(objective, ["the parser reads every kind"], GoalMode.Direct), Ct);

        Assert.Equal(TurnOutcome.EndTurn, result.Outcome);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        GoalStarted started = Assert.Single(events.OfType<GoalStarted>());
        Assert.Equal(objective, started.Objective);

        // The first turn's prompt is the whole statement, as before.
        string said = model.Requests[0].Messages.OfType<UserMessage>().Last().Text;
        Assert.StartsWith("Goal: " + objective + "\nAcceptance criteria:\n1. the parser reads every kind\n", said, StringComparison.Ordinal);

        // The whole statement is an artifact of the session, of the goal, recorded with its start.
        ArtifactRecorded whole = Assert.Single(events.OfType<ArtifactRecorded>(), static artifact => string.Equals(artifact.Tool, GoalText.Tool, StringComparison.Ordinal));
        Assert.Equal((ArtifactKind.Payload, TypedId.Format(started.GoalId), Encoding.UTF8.GetByteCount(said)), (whole.Kind, whole.Selector, (int)whole.Bytes));
        Assert.Equal(Index(events, static payload => payload is GoalStarted) + 1, Index(events, static payload => payload is ArtifactRecorded { Tool: GoalText.Tool }));

        // The section shows the beginning, cut at the end of a sentence, and the one line that names the artifact; never the end.
        string section = Section(model.Requests[0]);
        string id = TypedId.Format(whole.ArtifactId);
        Assert.Contains("\nobjective: Requirement 1 says what the parser does", section, StringComparison.Ordinal);
        Assert.Contains(". …\n", section, StringComparison.Ordinal);
        Assert.DoesNotContain("END-OF-SPEC", section, StringComparison.Ordinal);
        Assert.Contains(
            string.Create(CultureInfo.InvariantCulture, $"\nthe goal's text goes on past what is shown here: all of it ({length + 27} characters) is artifact {id}; read it with artifact op read, id {id}\n"),
            section,
            StringComparison.Ordinal);
        Assert.InRange(section.Length, 1, 3_000);
    }

    [Fact]
    public async Task At_the_threshold_the_section_shows_the_objective_whole_as_before_and_no_artifact_is_kept()
    {
        string objective = Objective(GoalText.WholeUnits);
        var model = new ReactiveModel(_ => ModelScript.Say("On it."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench _ = bench;

        await session.StartGoalAsync(new GoalSpec(objective, [new string('c', GoalText.CriterionUnits)], GoalMode.Direct), Ct);

        Assert.DoesNotContain((await bench.EventsAsync(session.SessionId)).OfType<ArtifactRecorded>(), static artifact => string.Equals(artifact.Tool, GoalText.Tool, StringComparison.Ordinal));
        string section = Section(model.Requests[0]);
        Assert.Contains("\nobjective: " + objective.Replace('\n', ' ') + "\ncriterion 1: " + new string('c', GoalText.CriterionUnits) + "\n", section, StringComparison.Ordinal);
        Assert.DoesNotContain("goes on past", section, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_long_criterion_is_shown_by_its_beginning_and_kept_whole_with_the_goal()
    {
        string criterion = Objective(2_500);
        var model = new ReactiveModel(_ => ModelScript.Say("On it."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench _ = bench;

        await session.StartGoalAsync(new GoalSpec("Build the parser", [criterion], GoalMode.Direct), Ct);

        string section = Section(model.Requests[0]);
        Assert.Contains("\nobjective: Build the parser\ncriterion 1: Requirement 1 says", section, StringComparison.Ordinal);
        Assert.DoesNotContain("END-OF-SPEC", section, StringComparison.Ordinal);
        Assert.Matches(Named(), section);
        Assert.Single((await bench.EventsAsync(session.SessionId)).OfType<ArtifactRecorded>(), static artifact => string.Equals(artifact.Tool, GoalText.Tool, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Past_what_one_goal_holds_the_goal_is_refused_with_the_real_reason_and_what_to_do_and_starts_no_turn()
    {
        var model = new ReactiveModel(_ => ModelScript.Say("Never."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench _ = bench;

        // Past the prompt the first turn takes; past it with the criteria; and text that takes six bytes a character in the record.
        MalformedValueException plain = await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(new GoalSpec(new string('a', GoalSpec.MaxText + 1), [], GoalMode.Direct), Ct));
        MalformedValueException together = await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(new GoalSpec(new string('a', GoalSpec.MaxText - 10), [new string('b', 11)], GoalMode.Direct), Ct));
        MalformedValueException escaped = await Assert.ThrowsAsync<MalformedValueException>(() => session.StartGoalAsync(new GoalSpec(new string('<', 180_000), [], GoalMode.Direct), Ct));

        Assert.Equal(
            "The goal cannot start: the objective, criteria and non-negotiable requirements are 399,001 characters, more than one goal can hold (399,000, and fewer when much of the text is not plain English letters, which take more room in the journal). Put the specification in a file in the folder and name it in the objective.",
            plain.Message);
        Assert.Equal(ErrorCodes.TextMalformed, plain.Code);
        Assert.Contains("are 399,001 characters", together.Message, StringComparison.Ordinal);
        Assert.Contains("are 180,000 characters, more than one goal can hold", escaped.Message, StringComparison.Ordinal);
        Assert.Empty((await bench.EventsAsync(session.SessionId)).OfType<TurnStarted>());
        Assert.Empty(model.Requests);
    }

    [Fact]
    public async Task The_largest_goal_one_goal_holds_starts_and_the_journal_keeps_it_whole()
    {
        string objective = Objective(GoalSpec.MaxText - 600);
        var model = new ReactiveModel(_ => ModelScript.Say("On it."));
        (KernelBench bench, SessionActor session) = await StartAsync(model);
        await using KernelBench _ = bench;

        await session.StartGoalAsync(new GoalSpec(objective, [new string('c', 600)], GoalMode.Direct), Ct);

        // The journal took it in one record, and the whole statement is kept as the goal's artifact.
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Equal(objective, Assert.Single(events.OfType<GoalStarted>()).Objective);
        Assert.True(Assert.Single(events.OfType<ArtifactRecorded>(), static artifact => string.Equals(artifact.Tool, GoalText.Tool, StringComparison.Ordinal)).Bytes > GoalSpec.MaxText);
    }

    [Fact]
    public async Task The_model_reads_the_whole_goal_back_with_artifact_after_context_pressure_a_restart_and_a_resume()
    {
        string objective = Objective(20_000);
        string whole = string.Empty;
        string[] files = ["a", "b", "c", "d", "e"];
        var model = new ReactiveModel(
        [
            .. files.Select(static name => (Func<IReadOnlyList<ModelRequest>, IReadOnlyList<ModelEvent>>)(_ => Call("read", $$"""{"path":"{{name}}.txt"}"""))),
            requests => Call("artifact", $$"""{"op":"read","id":"{{whole = Named().Match(Tail(requests[^1])).Groups["id"].Value}}"}"""),
            _ => Call("artifact", $$"""{"op":"search","query":"END-OF-SPEC-20000","id":"{{whole}}"}"""),
            _ => ModelScript.Say("Stopping here for now."),

            // The first request after the restart, the continuation's: the model takes the artifact the prompt names.
            requests => Call("artifact", $$"""{"op":"search","query":"END-OF-SPEC-20000","id":"{{Named().Match(requests[^1].Messages.OfType<UserMessage>().Last().Text).Groups["id"].Value}}"}"""),
            _ => ModelScript.Say("Done for now."),
        ]);
        (KernelBench bench, SessionActor session) = await StartAsync(model, new CompilerOptions(60_000));
        await using KernelBench _ = bench;
        foreach (string name in files)
        {
            bench.Tools.Files[name + ".txt"] = string.Join('\n', Enumerable.Range(1, 900).Select(n => string.Create(CultureInfo.InvariantCulture, $"{name} line {n} with some text to fill it")));
        }

        await session.StartGoalAsync(new GoalSpec(objective, [], GoalMode.Direct), Ct);

        // Under pressure the later requests stub the earlier reads; the section still names the artifact, and the model reads all of it.
        Assert.Equal(8, model.Requests.Count);
        string results = string.Join("\n", model.Requests[^1].Messages.OfType<ToolResultMessage>().Select(static message => message.Content));
        Assert.DoesNotContain("a line 450 with some text to fill it", results, StringComparison.Ordinal);
        Assert.Matches(Named(), Section(model.Requests[^1]));
        Assert.Equal(whole, Named().Match(Section(model.Requests[^1])).Groups["id"].Value);
        Assert.Contains("Goal: Requirement 1 says what the parser does", Result(model, 6), StringComparison.Ordinal);
        Assert.Contains("END-OF-SPEC-20000", Result(model, 7), StringComparison.Ordinal);

        // Paused, the Host restarted, the goal resumed and carried on: the continuation names the same artifact, which reads the same.
        await session.PauseGoalAsync(Ct);
        await bench.CrashAndRestartAsync();
        bench.Options = bench.Options with { ContinueGoals = true };
        session = await bench.OpenSessionAsync(session.SessionId);
        await session.ResumeAsync(Ct);
        var owner = new Owner(bench, session.SessionId);
        await session.ResumeGoalAsync(owner.AskAsync, Ct);
        await session.ContinueGoalAsync(Ct);

        // The resume question names the goal by its id and its beginning, not by 20,000 characters to read before approving (row D-P8-121).
        string named = Assert.Single(Assert.Single(owner.Asked).Fields, static field => string.Equals(field.Label, "Goal", StringComparison.Ordinal)).Value;
        Assert.StartsWith("gol_", named, StringComparison.Ordinal);
        Assert.EndsWith(" … (the beginning of 20,000 characters; the goal's tracker shows all of it)", named, StringComparison.Ordinal);
        Assert.InRange(named.Length, 1_000, 2_200);

        string continued = model.Requests[8].Messages.OfType<UserMessage>().Last().Text;
        Assert.StartsWith(GoalDriver.Marker, continued, StringComparison.Ordinal);
        Assert.Contains($"\nThe goal's whole text is artifact {whole}; read it with artifact op read, id {whole}, whenever you need more than the <goal> section shows.", continued, StringComparison.Ordinal);
        Assert.Contains("END-OF-SPEC-20000", Result(model, 9), StringComparison.Ordinal);
        Assert.Equal(whole, Named().Match(Section(model.Requests[9])).Groups["id"].Value);
    }

    [Fact]
    public void The_beginning_is_cut_after_a_paragraph_or_a_sentence_where_it_can_be_and_never_inside_a_pair()
    {
        string paragraphs = new string('p', 1_200) + "\n\n" + new string('q', 1_500);
        string sentences = new string('s', 1_200) + ". " + new string('t', 1_500);
        string words = new string('w', 1_200) + " " + new string('x', 1_500);
        string pairs = new string('y', 1_999) + "\U0001F600" + new string('z', 10);

        Assert.Equal(new string('p', 1_200), GoalText.Start(paragraphs, 2_000));
        Assert.Equal(new string('s', 1_200) + ".", GoalText.Start(sentences, 2_000));
        Assert.Equal(new string('w', 1_200), GoalText.Start(words, 2_000));
        Assert.Equal(new string('y', 1_999), GoalText.Start(pairs, 2_000));
        Assert.Equal("short", GoalText.Start("short", 2_000));
    }

    /// <summary>An owner who approves every question, journaling it and the grant as the Host does.</summary>
    private sealed class Owner(KernelBench bench, SessionId session)
    {
        public List<OwnerQuestion> Asked { get; } = [];

        public async Task<ControlConsumption> AskAsync(OwnerQuestion question, CancellationToken _)
        {
            Asked.Add(question);
            var id = ApprovalId.New(bench.Journal.Ids);
            await bench.AppendToSessionAsync(session, new ApprovalControlRequested(id, question.Subject, question.ActionDigest, question.PolicyRevision), new ApprovalGranted(id));
            return new ControlConsumption(id, question.ActionDigest);
        }
    }
}
