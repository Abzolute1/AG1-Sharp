using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Containment;
using Ag1.Domain.Policy;
using Ag1.Domain.Tools;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.Tools.Catalog;

/// <summary>The <c>shell</c> tool.</summary>
internal sealed class ShellSpec : ToolSpec
{
    private const string Description =
        "Run a command line with shell powershell (Windows PowerShell 5.1, the default), pwsh (PowerShell 7, where installed) or cmd; "
        + "never bash. In Windows PowerShell separate commands with ; (no && or ||), read variables as $env:NAME and quote paths "
        + "with spaces; > and Out-File write UTF-8. In Standard and Locked down, the workspace is the drive ws: (root ws:\\); use relative or ws: "
        + "paths there, not another drive. In Full access, keep an absolute local path the user names when its folder is already granted (use Set-Location "
        + "inside the command to work there); do not replace it with ws:. Standard and Locked down use a sandbox: it reads the workspace, writes it unless the session is read-only, "
        + "has no network and an empty user profile. In Full access, shell commands start directly with the user's normal non-elevated Windows "
        + "account, so they can use installed local tools and the user's PATH and profile against the granted folder. They never request UAC, "
        + "and commands that access credential stores or perform clearly destructive machine-wide actions are refused. Start a graphical "
        + "or background local tool, such as Ghidra, with job action start so AG1 keeps its process tree and can stop it; shell is for a "
        + "foreground command that ends with this call. Output and "
        + "errors are merged as UTF-8. Returns exit code, size, sha256 and output (past 24 KiB: start, failures, end; "
        + "whole via artifact). Commands that stop or kill processes are refused; end a job with job action stop. Stopped after "
        + "timeoutMs or 8 MiB of output.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["command"],
          "properties": {
            "command": { "type": "string", "minLength": 1 },
            "shell": { "type": "string", "enum": ["powershell", "pwsh", "cmd"] },
            "timeoutMs": { "type": "integer", "minimum": 1000, "maximum": 600000, "description": "Default 120000." },
            "cwd": { "type": "string", "minLength": 1, "description": "Working folder. Default: the root." },
            "description": { "type": "string", "maxLength": 200, "description": "What it is for, in plain words." }
          }
        }
        """;

    // Room for the lines above the output: how the command ended, and the size and digest of its output.
    private const int HeaderReserveBytes = 512;

    public ShellSpec()
        : base(Describe(ToolNames.Shell, Description, InputSchema, ToolEffect.Execute, ContainmentTier.ReadOnly, mutatesWorkspace: true, ToolLimits.ResultBytes, EveryWorkingPhase, ["shell", "cwd"]))
    {
    }

    public override string? Check(JsonElement arguments) => CheckPath(arguments, "cwd");

    public override string? RuleDefault(string argument) => string.Equals(argument, "shell", StringComparison.Ordinal) ? ShellInvocation.PowerShell : null;

    public override int TimeoutMs(JsonElement arguments) =>
        arguments.TryGetProperty("timeoutMs", out JsonElement timeout) ? timeout.GetInt32() : Entry.TimeoutMsDefault;

    /// <inheritdoc />
    public override CommandBinding? Command(JsonElement arguments, ToolHostEnvironment environment) =>
        environment.FindInterpreter(Text(arguments, "shell") ?? ShellInvocation.PowerShell) is { } interpreter
            ? ShellInvocation.Binding(interpreter, Text(arguments, "command")!, Text(arguments, "cwd"), TimeoutMs(arguments))
            : null;

    /// <summary>The fields an approver sees, made from the same binding the action digest binds (plan revision 29).</summary>
    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview)
    {
        CommandBinding? binding = Command(arguments, environment);
        return
        [
            new ApprovalField("Command", Text(arguments, "command")!),
            new ApprovalField("Shell", Text(arguments, "shell") ?? ShellInvocation.PowerShell),
            // What the Host pinned and derives: complete under Details, not read before Approve (plan revision 97, C41).
            new ApprovalField("Interpreter", binding is null ? "(not available)" : $"{binding.Interpreter.Path} (sha256 {ExpectedDigest.Hex(binding.Interpreter.Sha256)})", Detail: true),
            new ApprovalField("Command line", binding?.CommandLine ?? "(not available)", Detail: true),
            new ApprovalField("Working directory", Text(arguments, "cwd") ?? "(workspace root)"),
            new ApprovalField("Time limit", string.Create(CultureInfo.InvariantCulture, $"{TimeoutMs(arguments)} ms")),
        ];
    }

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<ShellData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append(data switch
        {
            { TimedOut: true } => "the command ran into its time limit and was stopped",
            { OutputLimit: true } => "the command produced more output than one call may and was stopped",
            { ExitCode: { } code } => string.Create(CultureInfo.InvariantCulture, $"exit code: {code}"),
            _ => "the command was stopped",
        }).Append('\n');
        // What matters about long output is how it ended, so it is the end that is kept within the budget. Output kept whole is
        // shown by the Kernel, from the artifact that holds it (2026-12-11). What is shown is cleaned of what a terminal would not show.
        string tail = data.Kept == true ? string.Empty : TextFile.Suffix(data.Tail, Entry.ResultBudgetBytes - HeaderReserveBytes);
        text.Append(CultureInfo.InvariantCulture, $"output: {data.OutputBytes} bytes, sha256 {data.OutputSha256}");
        text.Append(data.Kept switch
        {
            true => "; " + KeptOutputWords.Ending,
            false => "; " + KeptOutputWords.Lost,
            null => TextFile.ByteCount(tail) < data.OutputBytes ? "; only the end is shown" : string.Empty,
        }).Append('\n');
        if (data.Note is { } note)
        {
            text.Append("note: ").Append(note).Append('\n');
        }

        return text.Append(OutputText.Terminal(tail)).ToString();
    }

    /// <summary>
    /// What a failed call adds to its error line: the command's ending and output, or nothing for a command the tool host refused
    /// before it started, whose error line already says why (a network command, a process kill).
    /// </summary>
    public override string RenderFailureDetail(ToolReceipt receipt) =>
        ToolJson.ReadData<ShellData>(receipt.Data) is not { } data || data is { Blocked: not null, ExitCode: null, TimedOut: false, OutputLimit: false, OutputBytes: 0 }
            ? string.Empty
            : Render(receipt);
}
