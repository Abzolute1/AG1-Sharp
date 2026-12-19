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

/// <summary>
/// The <c>job</c> tool (design spec P4.4 contract 15; plan revision 51, design notes
/// J1 to J7): a command that runs in the background in the session's command tier — contained T2 except in Full
/// access, where it uses the normal non-elevated Windows account — for at most 24 hours, with its status, the end
/// of its output, and a way to stop it.
/// </summary>
internal sealed class JobSpec : ToolSpec
{



    private const string Description =
        "Run a long command in the background, such as a build or a test watcher. action start runs command (shell and cwd as for "
        + "the shell tool) and returns the job's id at once; status says whether it runs and how it ended; tail shows the end of "
        + "its output; stop ends it and all it started. In Standard and Locked down it stays in the shell sandbox; in Full access it "
        + "uses the normal non-elevated Windows account so installed local tools can keep running. Keep an absolute local path the user names when its "
        + "folder is already granted (use Set-Location inside command to work there), rather than replacing it with ws:. It never requests UAC and still "
        + "refuses credential-store and clearly destructive machine-wide commands. At most 24 hours; at most 20 at a time. Use shell "
        + "for anything that ends within a few minutes.";

    private const string InputSchema = """
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["action"],
          "properties": {
            "action": { "type": "string", "enum": ["start", "status", "tail", "stop"] },
            "command": { "type": "string", "minLength": 1 },
            "shell": { "type": "string", "enum": ["powershell", "pwsh", "cmd"] },
            "cwd": { "type": "string", "minLength": 1 },
            "jobId": { "type": "string", "description": "As start returned it." },
            "bytes": { "type": "integer", "minimum": 1, "maximum": 65536, "description": "tail: bytes from the end. Default 8192." }
          }
        }
        """;

    // Room for the lines above the output: the job, its state and the size of its output.
    private const int HeaderReserveBytes = 512;

    public JobSpec()
        : base(Describe(ToolNames.Job, Description, InputSchema, ToolEffect.Execute, ContainmentTier.Write, mutatesWorkspace: true, ToolLimits.ResultBytes, ChangingPhases, ["action", "shell", "cwd"]))
    {
    }

    public override string? Check(JsonElement arguments)
    {
        string action = Text(arguments, "action")!;
        if (string.Equals(action, "start", StringComparison.Ordinal))
        {
            return Text(arguments, "command") is null ? "start names the command to run." : arguments.TryGetProperty("jobId", out _) ? "start is given no jobId; it returns one." : CheckPath(arguments, "cwd");
        }

        return Text(arguments, "jobId") is not { } job || !Domain.Ids.JobId.TryParse(job, out _) ? $"{action} names the job, by the jobId start returned."
            : Text(arguments, "command") is not null ? $"{action} takes no command."
            : null;
    }

    public override string? RuleDefault(string argument) => string.Equals(argument, "shell", StringComparison.Ordinal) ? ShellInvocation.PowerShell : null;

    /// <inheritdoc />
    public override CommandBinding? Command(JsonElement arguments, ToolHostEnvironment environment) =>
        string.Equals(Text(arguments, "action"), "start", StringComparison.Ordinal)
        && environment.FindInterpreter(Text(arguments, "shell") ?? ShellInvocation.PowerShell) is { } interpreter
            ? ShellInvocation.Binding(interpreter, Text(arguments, "command")!, Text(arguments, "cwd"), ToolLimits.JobLifetimeMs)
            : null;

    public override IReadOnlyList<ApprovalField> Describe(JsonElement arguments, ToolHostEnvironment environment, string? preview)
    {
        if (!string.Equals(Text(arguments, "action"), "start", StringComparison.Ordinal))
        {
            return [new ApprovalField("Action", Text(arguments, "action")!), new ApprovalField("Job", Text(arguments, "jobId")!)];
        }

        CommandBinding? binding = Command(arguments, environment);
        return
        [
            new ApprovalField("Action", "start a background job"),
            new ApprovalField("Command", Text(arguments, "command")!),
            new ApprovalField("Shell", Text(arguments, "shell") ?? ShellInvocation.PowerShell),
            // What the Host pinned and derives: complete under Details, not read before Approve (plan revision 97, C41).
            new ApprovalField("Interpreter", binding is null ? "(not available)" : $"{binding.Interpreter.Path} (sha256 {ExpectedDigest.Hex(binding.Interpreter.Sha256)})", Detail: true),
            new ApprovalField("Command line", binding?.CommandLine ?? "(not available)", Detail: true),
            new ApprovalField("Working directory", Text(arguments, "cwd") ?? "(workspace root)"),
            new ApprovalField("Time limit", "24 hours, then it is stopped"),
        ];
    }

    public override string Render(ToolReceipt receipt)
    {
        if (ToolJson.ReadData<JobData>(receipt.Data) is not { } data)
        {
            return receipt.Data.GetRawText();
        }

        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"job {data.JobId}: ").Append(data switch
        {
            { State: "running", Pid: { } pid } when string.Equals(data.Action, "start", StringComparison.Ordinal) => string.Create(CultureInfo.InvariantCulture, $"started, process {pid}"),
            { State: "running" } => "running",
            { State: "exited", ExitCode: { } code } => string.Create(CultureInfo.InvariantCulture, $"exited with code {code}"),
            { State: "blocked" } => "not started",
            _ => "not known to this tool host: it ended with an earlier tool host or before a restart, and its end was not observed",
        }).Append('\n');
        // A job refused before it started: its error line says why.
        if (data.State is "lost" or "blocked" || string.Equals(data.Action, "start", StringComparison.Ordinal))
        {
            return text.ToString();
        }

        // Output kept whole with the exit is shown by the Kernel, from the artifact that holds it (2026-12-11).
        string tail = data.Kept == true ? string.Empty : TextFile.Suffix(data.Tail, Entry.ResultBudgetBytes - HeaderReserveBytes);
        text.Append(CultureInfo.InvariantCulture, $"output: {data.OutputBytes} bytes");
        text.Append(data.Kept == true ? "; " + Domain.Tools.KeptOutputWords.Ending : TextFile.ByteCount(tail) < data.OutputBytes ? "; only the end is shown" : string.Empty).Append('\n');
        return text.Append(Domain.Tools.OutputText.Terminal(tail)).ToString();
    }

    public override string RenderFailureDetail(ToolReceipt receipt) => ToolJson.ReadData<JobData>(receipt.Data) is null ? string.Empty : Render(receipt);
}
