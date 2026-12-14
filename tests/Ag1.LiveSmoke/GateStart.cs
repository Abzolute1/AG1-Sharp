using System.Globalization;

namespace Ag1.LiveSmoke;

/// <summary>
/// The command line and the opt-in. The paid run happens only with <c>AG1S_LIVE=1</c> in the environment and an explicit
/// <c>--budget</c>. <c>--plan</c> prints what a run would do and the most it could cost; <c>--check-key</c> asks the gate's Host
/// whether the key is stored; neither can send a model request, and neither needs the opt-in.
/// </summary>
internal static class GateStart
{
    /// <summary>The usage text.</summary>
    public const string Usage = """
        usage: Ag1.LiveSmoke --budget <weighted tokens> [--extended] [--max-requests <n>] [--max-tokens <n>] [--model claude-sonnet-5-5] [--effort high] [--data <folder>] [--plan]
               Ag1.LiveSmoke --check-key [--data <folder>]
          The run needs AG1S_LIVE=1. --budget is required (proposed 80000, at most 100000). --extended runs scenarios g to m instead,
          each under its own cap, with a budget of at most 300000 and at most 100 requests (90 unless --max-requests says otherwise).
          --plan prints the plan and its cost ceiling; --check-key says whether the key is stored. Neither sends anything.
          See live-test notes
        """;

    private static readonly string[] Valued = ["--budget", "--max-requests", "--max-tokens", "--model", "--effort", "--data"];

    /// <summary>What <paramref name="args"/> ask for, with the environment <paramref name="variable"/> reads.</summary>
    public static GateCommand Parse(IReadOnlyList<string> args, Func<string, string?> variable)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(variable);
        if (args is ["--toolchain-sid"])
        {
            return new GateCommand(GateMode.ToolchainSid, null, null);
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        GateMode mode = GateMode.Run;
        bool extended = false;
        for (int index = 0; index < args.Count; index++)
        {
            string name = args[index];
            if (string.Equals(name, "--extended", StringComparison.Ordinal) && !extended)
            {
                extended = true;
            }
            else if (name is "--plan" or "--check-key" && mode == GateMode.Run)
            {
                mode = string.Equals(name, "--plan", StringComparison.Ordinal) ? GateMode.Plan : GateMode.CheckKey;
            }
            else if (Valued.Contains(name, StringComparer.Ordinal) && index + 1 < args.Count && !values.ContainsKey(name))
            {
                values[name] = args[++index];
            }
            else
            {
                return new GateCommand(mode, null, "unknown, repeated or incomplete argument '" + name + "'\n" + Usage, UsageError: true);
            }
        }

        if (mode == GateMode.Run && !string.Equals(variable(GateLimits.OptInVariable), GateLimits.OptInValue, StringComparison.Ordinal))
        {
            return new GateCommand(mode, null, $"it runs only with {GateLimits.OptInVariable}={GateLimits.OptInValue} in its environment, which says a person chose this paid run");
        }

        string? budgetText = values.GetValueOrDefault("--budget") ?? (mode == GateMode.CheckKey ? GateLimits.ProposedBudget.ToString(CultureInfo.InvariantCulture) : null);
        if (budgetText is null)
        {
            long proposed = extended ? GateLimits.ExtendedBudgetCap : GateLimits.ProposedBudget;
            return new GateCommand(mode, null, Invariant($"--budget is required: the most weighted tokens the run may spend (proposed {proposed}, a ceiling of {GateLimits.Usd(GateLimits.CeilingUsd(proposed))})"));
        }

        if (!long.TryParse(budgetText, NumberStyles.None, CultureInfo.InvariantCulture, out long budget)
            || !Number(values, "--max-requests", extended ? GateLimits.ExtendedDefaultMaxRequests : GateLimits.DefaultMaxRequests, out int requests)
            || !Number(values, "--max-tokens", GateLimits.DefaultMaxTokens, out int tokens))
        {
            return new GateCommand(mode, null, "--budget, --max-requests and --max-tokens are whole numbers", UsageError: true);
        }

        var settings = new GateSettings(
            values.GetValueOrDefault("--model", GateLimits.Model),
            values.GetValueOrDefault("--effort", GateLimits.Effort),
            budget,
            requests,
            tokens,
            values.GetValueOrDefault("--data", GateSettings.DefaultDataDirectory),
            extended);
        return GuardRails.Check(settings) is { } wrong ? new GateCommand(mode, null, wrong) : new GateCommand(mode, settings, null);
    }

    private static bool Number(Dictionary<string, string> values, string name, int fallback, out int value)
    {
        value = fallback;
        return !values.TryGetValue(name, out string? text) || int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
