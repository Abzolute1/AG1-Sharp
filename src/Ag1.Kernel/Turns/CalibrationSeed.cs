using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Sessions;

namespace Ag1.Kernel.Turns;

/// <summary>
/// The seed of a session's calibration (design spec P5.4 contract 10, AS-21; plan revision 65,
/// design notes C4): once, before its first compile, the history text of that request, the
/// user's first message, is counted exactly by the local server's own tokenizer. When the count comes, it is journaled
/// with the heuristic estimate of the same text, and the session starts under their ratio. When none comes, nothing is
/// journaled, nothing surfaces, and the session starts at 1.
/// </summary>
internal static class CalibrationSeed
{
    /// <summary>Seeds the calibration of <paramref name="journal"/>'s session from <paramref name="prompt"/>, when it is to be seeded.</summary>
    public static async Task SeedAsync(SessionJournal journal, KernelPorts ports, KernelOptions options, TurnId turn, string prompt, CancellationToken cancellationToken)
    {
        if (!options.CalibrateTokens || ports.Tokens is null || !options.Provider.Local || journal.Record.Calibration.Started)
        {
            return;
        }

        // A prompt is 1 character or more, so its estimate is at least 1; a session that calibrates has the options' factor at 1.
        int estimated = ContextBudget.From(options.Context).EstimateTokens(prompt.Length);
        if (await ports.Tokens.CountAsync(prompt, options.Provider, cancellationToken).ConfigureAwait(false) is not { } exact || exact <= 0)
        {
            return;
        }

        await journal.AppendAsync([new ContextCalibrationSeeded(turn, exact, estimated)]).ConfigureAwait(false);
    }
}
