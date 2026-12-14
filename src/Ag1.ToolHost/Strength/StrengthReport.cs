using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tools;
using Ag1.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Strength;

/// <summary>
/// What a strength check found, gathered as it runs, and the result it ends with (2026-12-10): a report, written whole as the check's output
/// and so kept as its artifact, and the result data the receipt records. It passes, exit code 0, only when the tests caught at least nine in
/// ten of at least twenty changes, or of every site when there are fewer; anything not measured fails.
/// </summary>
internal sealed class StrengthReport
{
    private readonly string _verifier;
    private readonly string? _skill;
    private readonly List<(Mutation Change, bool Caught, string Before, string After, TestRun Run)> _measured = [];
    private readonly List<string> _notes = [];

    /// <summary>A report for <paramref name="verifier"/>, naming <paramref name="skill"/> when its tests miss changes (skills of 2026-12-10).</summary>
    public StrengthReport(string verifier, string? skill = null)
    {
        _verifier = verifier;
        _skill = skill;
    }

    /// <summary>The seed of the draw, in hex.</summary>
    public string Seed { get; set; } = string.Empty;

    /// <summary>How long the tests took in the unchanged copy; null until they passed there.</summary>
    public long? UnchangedMs { get; set; }

    /// <summary>How many source files, places and goal files the changes were drawn from.</summary>
    public (int Files, int Sites, int GoalFiles) Drawn { get; set; }

    /// <summary>How many changes were drawn.</summary>
    public int Planned { get; set; }

    /// <summary>Adds a line of what was done, such as how the dependencies were reached.</summary>
    public void Note(string line) => _notes.Add(line);

    /// <summary>Records one measured change.</summary>
    public void Measured(Mutation change, string source, TestRun run)
    {
        (string before, string after) = change.Lines(source);
        _measured.Add((change, !run.Passed, before, after, run));
    }

    /// <summary>The result of a check that measured what it measured, with <paramref name="problem"/> when it could not measure all, or anything.</summary>
    public async Task<ToolOutcome> OutcomeAsync(ToolContext context, string? problem, string? output = null)
    {
        int caught = _measured.Count(static one => one.Caught);
        StrengthChangeData[] survivors =
        [
            .. _measured.Where(static one => !one.Caught)
                .Select(static one => new StrengthChangeData(one.Change.Path, one.Change.Line, one.Before, one.After))
                .OrderBy(static one => one.Path, StringComparer.Ordinal).ThenBy(static one => one.Line),
        ];
        var summary = new StrengthSummary(caught, _measured.Count, Drawn.Sites, survivors, Drawn.Files, Drawn.GoalFiles, Seed, UnchangedMs, problem);
        bool passed = problem is null && new Ag1.Contracts.Events.StrengthResults(caught, _measured.Count, Drawn.Sites, []).Meets();
        byte[] text = Encoding.UTF8.GetBytes(Text(summary, passed, output));
        await context.Output.WriteAsync(ToolStreams.Output, text, CancellationToken.None).ConfigureAwait(false);
        var tail = new OutputTail(ToolLimits.ShellTailBytes);
        tail.Append(text);
        var data = new StrengthData(_verifier, passed ? 0 : 1, TimedOut: false, OutputLimit: false, text.Length, ExpectedDigest.Hex(new Sha256Digest(SHA256.HashData(text))), tail.Text(), summary, _skill);
        EffectCertainty effect = context.Config.Tier >= ContainmentTier.Write ? EffectCertainty.Committed : EffectCertainty.None;
        return new ToolOutcome(ToolStatus.Succeeded, effect, ToolJson.WriteData(data), Error: null, Target: null, passed ? 0 : 1);
    }

    /// <summary>The whole report: the verdict as the model reads it, how the copy was made, and every change with what the tests did.</summary>
    private string Text(StrengthSummary summary, bool passed, string? output)
    {
        var data = new StrengthData(_verifier, passed ? 0 : 1, false, false, 0, string.Empty, string.Empty, summary, _skill);
        var text = new StringBuilder(data.Render());
        foreach (string note in _notes)
        {
            text.Append(note).Append('\n');
        }

        if (_measured.Count > 0)
        {
            text.Append(CultureInfo.InvariantCulture, $"every change ({_measured.Count} of {Planned} drawn), in the order made:\n");
            foreach ((Mutation change, bool caught, string before, string after, TestRun run) in _measured)
            {
                string how = run.TimedOut ? "caught: ran past its time" : caught ? string.Create(CultureInfo.InvariantCulture, $"caught: exit code {run.ExitCode}") : "not noticed";
                text.Append(CultureInfo.InvariantCulture, $"{change.Path}:{change.Line} {how} ({run.Elapsed.TotalSeconds:0.0} s)\n  before: {before}\n  after:  {after}\n");
            }
        }

        if (output is not null)
        {
            text.Append("the end of the test output in the copy:\n").Append(output);
        }

        return text.ToString();
    }
}
