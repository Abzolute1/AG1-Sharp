using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Arguments;

namespace Ag1.ToolHost.Strength;

/// <summary>
/// A strength check (2026-12-10, the rigorous goal): whether the project's tests notice changes of the code they test. It runs where the
/// test verifier runs, with the same rights, the same pinned command line and the preload, but in a copy of the project
/// (<see cref="ScratchCopy"/>), so the workspace is only read. The tests run once in the unchanged copy, and must pass there; then for each
/// change drawn (<see cref="MutationDraw"/>) the one file is changed, the tests run, and the file is put back. A change is caught when the
/// tests fail, or run longer than three times the unchanged run and ten seconds. Before its own time limit would be reached the check stops
/// and reports what it measured, as failed; and anything it could not measure fails.
/// </summary>
internal sealed class StrengthRun
{
    /// <summary>The time a run may take beyond three times the unchanged run's.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    private readonly ToolContext _context;
    private readonly CheckInvocationArguments _call;
    private readonly CommandBinding _binding;
    private readonly StrengthReport _report;
    private readonly long _started;
    private readonly TimeSpan _budget;

    private StrengthRun(ToolContext context, CheckInvocationArguments call, CommandBinding binding)
    {
        _context = context;
        _call = call;
        _binding = binding;
        _report = new StrengthReport(call.Verifier, call.Skill);
        _started = context.Time.GetTimestamp();

        // The check ends before the call's own limit would stop it unheard: by a tenth of it, at most 30 s.
        _budget = TimeSpan.FromMilliseconds(context.TimeoutMs - Math.Min(30_000, context.TimeoutMs / 10));
    }

    /// <summary>Whether <paramref name="invocation"/> is a strength check.</summary>
    public static bool Requested(VerifierInvocation invocation) => string.Equals(invocation.Kind, VerifierKinds.Strength, StringComparison.Ordinal);

    /// <summary>Runs the check <paramref name="call"/>, with <paramref name="binding"/> as the bound command line of the profile's test.</summary>
    public static async Task<ToolOutcome> RunAsync(ToolContext context, CheckInvocationArguments call, CommandBinding binding, InterpreterIdentity? cmd, CancellationToken cancellationToken)
    {
        PathGlob[] protect = Globs(call.Protect ?? []);
        var run = new StrengthRun(context, call, binding);
        using PinnedExecutable interpreter = CheckTool.Pin(binding.Interpreter);
        ScratchCopy? copy = null;
        try
        {
            try
            {
                copy = await ScratchCopy.CreateAsync(context.Workspace, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or Ag1Exception)
            {
                return await run._report.OutcomeAsync(context, "not measured: the project could not be copied: " + failed.Message).ConfigureAwait(false);
            }

            return await run.MeasureAsync(copy, interpreter.Path, cmd, protect, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            copy?.Dispose();
        }
    }

    private TimeSpan Remaining => _budget - _context.Time.GetElapsedTime(_started);

    private static PathGlob[] Globs(IReadOnlyList<string> globs)
    {
        var parsed = new List<PathGlob>();
        foreach (string text in globs)
        {
            parsed.Add(PathGlob.TryParse(text, out PathGlob? glob, out string? problem)
                ? glob!
                : throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"The protected glob '{text}' is refused: {problem}."));
        }

        return [.. parsed];
    }

    /// <summary>The dependencies made reachable, the unchanged run, and then the changes.</summary>
    private async Task<ToolOutcome> MeasureAsync(ScratchCopy copy, string interpreter, InterpreterIdentity? cmd, PathGlob[] protect, CancellationToken cancellationToken)
    {
        _report.Seed = Convert.ToHexStringLower(copy.Digest);
        string? unreachable;
        try
        {
            unreachable = await copy.LinkDependenciesAsync(_context, cmd, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is IOException or UnauthorizedAccessException or Ag1Exception)
        {
            unreachable = "the project's dependencies could not be reached from a copy: " + failed.Message;
        }

        copy.Dependencies.ForEach(_report.Note);
        if (unreachable is not null)
        {
            return await _report.OutcomeAsync(_context, "not measured: " + unreachable).ConfigureAwait(false);
        }

        string directory = _call.Cwd is null ? copy.Root : copy.PathOf(_call.Cwd);
        TimeSpan first = Remaining > TimeSpan.Zero ? Remaining : TimeSpan.FromSeconds(1);
        TestRun unchanged = await TestRun.RunAsync(_context, interpreter, _binding.CommandLine, directory, first, cancellationToken).ConfigureAwait(false);
        if (!unchanged.Passed)
        {
            string how = unchanged.TimedOut ? "they ran until the check's time limit" : $"exit code {unchanged.ExitCode}";
            return await _report.OutcomeAsync(
                _context,
                $"not measured: the tests do not pass in a copy of the project ({how}); whatever they depend on in the workspace's own location, the copy in a temporary folder does not have. The end of their output follows.",
                unchanged.Tail).ConfigureAwait(false);
        }

        _report.UnchangedMs = (long)unchanged.Elapsed.TotalMilliseconds;
        StrengthSources sources = StrengthSources.Collect(copy, protect, _call.Focus);
        _report.Drawn = (sources.Files, sources.Sites, sources.GoalFiles);
        if (sources.Sites == 0)
        {
            return await _report.OutcomeAsync(
                _context,
                "not measured: no source line could be changed. A change is made only in JavaScript (.js, .mjs, .cjs) outside the tests and configuration the profile protects and outside node_modules, dist, build and coverage.").ConfigureAwait(false);
        }

        return await ChangesAsync(copy, sources, interpreter, directory, (3 * unchanged.Elapsed) + Grace, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Each drawn change made alone, the tests run, and the file put back; stopped before the time limit would be passed.</summary>
    private async Task<ToolOutcome> ChangesAsync(ScratchCopy copy, StrengthSources sources, string interpreter, string directory, TimeSpan limit, CancellationToken cancellationToken)
    {
        IReadOnlyList<Mutation> drawn = MutationDraw.Draw(sources.ByFile, copy.Digest);
        _report.Planned = drawn.Count;
        int made = 0;
        foreach (Mutation change in drawn)
        {
            if (Remaining < limit)
            {
                return await _report.OutcomeAsync(_context, $"failed: stopped at the time limit after {made} changes of {drawn.Count}; give the check a longer timeoutMs, or make the tests faster").ConfigureAwait(false);
            }

            string file = copy.PathOf(change.Path);
            TestRun run;
            try
            {
                await File.WriteAllBytesAsync(file, sources.Changed(change), cancellationToken).ConfigureAwait(false);
                run = await TestRun.RunAsync(_context, interpreter, _binding.CommandLine, directory, limit, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                await File.WriteAllBytesAsync(file, sources.Original(change.Path), CancellationToken.None).ConfigureAwait(false);
            }

            _report.Measured(change, sources.TextOf(change.Path), run);
            made++;
        }

        return await _report.OutcomeAsync(_context, problem: null).ConfigureAwait(false);
    }
}
