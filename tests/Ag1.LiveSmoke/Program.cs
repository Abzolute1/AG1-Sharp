using System.Globalization;
using Ag1.Security.Windows.Grants;

namespace Ag1.LiveSmoke;

/// <summary>
/// <c>Ag1.LiveSmoke</c>: the live smoke gate (design spec §10.5) against Claude Sonnet 5.5 at effort high, run by hand only:
/// <c>AG1S_LIVE=1</c> and <c>--budget</c> are both required for the run. Exit codes: 0 every scenario passed or was not observable
/// (or a plan or key check succeeded), 1 one failed, 2 the budget or the request limit stopped the run, 3 the gate refused to start,
/// 64 the command line was wrong.
/// </summary>
internal static class Program
{
    private const int Usage = 64;

    public static async Task<int> Main(string[] args)
    {
        if (args is ["--local", .. var rest])
        {
            using var stopped = new CancellationTokenSource();
            Console.CancelKeyPress += (_, press) =>
            {
                press.Cancel = true;
                stopped.Cancel();
            };
            return await LocalTrial.RunAsync(rest, stopped.Token).ConfigureAwait(false);
        }

        GateCommand command = GateStart.Parse(args, Environment.GetEnvironmentVariable);
        if (command.Mode == GateMode.ToolchainSid)
        {
            await Console.Out.WriteLineAsync(ContainedExecutables.Sid).ConfigureAwait(false);
            return 0;
        }

        if (command.Settings is not { } settings)
        {
            await Console.Error.WriteLineAsync("The live smoke gate refused to run: " + command.Refusal).ConfigureAwait(false);
            return command.UsageError ? Usage : SmokeGate.Refused;
        }

        GateRig rig = GateRig.Live();
        using var interrupted = new CancellationTokenSource();
        Console.CancelKeyPress += (_, press) =>
        {
            press.Cancel = true;
            interrupted.Cancel();
        };

        switch (command.Mode)
        {
            case GateMode.Plan:
                (int characters, int bytes, int tokens) = HeadEstimate.Measure();
                await Console.Out.WriteLineAsync(SmokeGate.Plan(settings, rig)).ConfigureAwait(false);
                await Console.Out.WriteLineAsync(string.Create(CultureInfo.InvariantCulture, $"  fixed head (system prompt and tools): {characters:N0} characters, {bytes:N0} bytes, about {tokens:N0} tokens by the product's estimate")).ConfigureAwait(false);
                return 0;
            case GateMode.CheckKey:
                return await SmokeGate.CheckKeyAsync(settings, rig, Console.Out, interrupted.Token).ConfigureAwait(false);
            default:
                return (await SmokeGate.RunAsync(settings, rig, Console.Out, interrupted.Token).ConfigureAwait(false)).ExitCode;
        }
    }
}
