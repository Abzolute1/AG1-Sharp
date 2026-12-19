using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Goals;

/// <summary>Additional retry pressure for simple test commands. Keep the ordinary exact guard for every call.</summary>
internal static class TestRetry
{
    private static readonly System.Buffers.SearchValues<char> Syntax = System.Buffers.SearchValues.Create(['\r', '\n', '"', '\'', '`', '$', '%', ';', '|', '&', '>', '<', '(', ')', '^']);

    public static Sha256Digest? Identity(string tool, JsonElement arguments, GoalId goal)
    {
        if (!string.Equals(tool, "shell", StringComparison.Ordinal) || !arguments.TryGetProperty("command", out JsonElement member)
            || member.GetString() is not { } command || command.AsSpan().ContainsAny(Syntax))
        {
            return null;
        }

        string[] tokens = command.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        int prefix = tokens switch
        {
            ["dotnet", "test", ..] or ["npm" or "pnpm" or "yarn" or "cargo", "test", ..] or ["go", "test", ..] => 2,
            ["npx", "playwright", "test", ..] or ["python" or "python3", "-m", "pytest", ..] => 3,
            ["pytest" or "vitest" or "jest", ..] => 1,
            ["npx", "vitest" or "jest", ..] => 2,
            _ => 0,
        };
        if (prefix == 0)
        {
            return null;
        }

        var kept = new List<string>(tokens.Take(prefix));
        for (int i = prefix; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (token is "--reporter" or "--verbosity" && i + 1 < tokens.Length && !tokens[i + 1].StartsWith('-'))
            {
                i++;
            }
            else if (!token.StartsWith("--reporter=", StringComparison.Ordinal) && !token.StartsWith("--verbosity=", StringComparison.Ordinal)
                && token is not ("--color" or "--no-color"))
            {
                kept.Add(token);
            }
        }

        // Preserve the selected tests, project, interpreter, working directory and timeout. Never parse shell expressions.
        string cwd = arguments.TryGetProperty("cwd", out JsonElement folder) ? folder.GetRawText() : "null";
        string shell = arguments.TryGetProperty("shell", out JsonElement interpreter) ? interpreter.GetString() ?? "powershell" : "powershell";
        string timeout = arguments.TryGetProperty("timeoutMs", out JsonElement limit) ? limit.GetRawText() : "default";
        return RepetitionGuard.RevisionOf($"{goal}\n{cwd}\n{shell}\n{timeout}\n{string.Join(' ', kept)}");
    }

    public static GuardObserved? Failure(GuardKey key, ToolReceipt receipt)
    {
        if (key.TestRun is not { } test)
        {
            return null;
        }

        string? status = receipt.ShellExitCode() is int code && code != 0
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"exit {code}")
            : receipt.Data.ValueKind == JsonValueKind.Object && receipt.Data.TryGetProperty("timedOut", out JsonElement flag)
                && flag.ValueKind == JsonValueKind.True ? "timeout" : null;
        return status is null ? null : new GuardObserved(GuardObserved.TestFailure, test, RepetitionGuard.RevisionOf(status), key.Target);
    }
}
