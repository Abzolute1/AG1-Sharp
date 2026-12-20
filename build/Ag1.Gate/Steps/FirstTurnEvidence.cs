using System.Text.Json;

namespace Ag1.Gate.Steps;

/// <summary>
/// The fixed p3-first-turn transcript ends with "Done." even if a tool failed. Check the actual file and
/// the three tool results that reached the model. Never send the command output or a blob to the job log.
/// </summary>
internal static class FirstTurnEvidence
{
    private const string Ok = "ok";
    private const string Missing = "missing";

    public static string? Check(int exitCode, string notes, IEnumerable<string> blobs)
    {
        string file = FileState(notes);
        string[] tasks = [Missing, Missing, Missing];
        foreach (string path in blobs)
        {
            ReadResult(path, tasks);
            if (new FileInfo(path).Length < 64 * 1024)
            {
                string markers = Labels(System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)));
                if (markers.Length > 0)
                {
                    Console.WriteLine($"Known fixture labels [{markers}]");
                }
            }
        }

        return exitCode == 0 && file is Ok && tasks.All(static task => task is Ok)
            ? null
            : $"ag1s run p3-first-turn exited {exitCode}. NOTES.md {file}, read {tasks[0]}, shell {tasks[1]}, write {tasks[2]}.";
    }


    internal static void ShowFailure(string root)
    {
        string path = Path.Combine(root, "logs", "host.log");
        if (File.Exists(path))
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var lines = new StreamReader(stream);
            for (int n = 0; n < 100 && lines.ReadLine() is { } line; n++)
            {
                if (line.Contains("ERROR", StringComparison.Ordinal) || line.Contains("Exception", StringComparison.Ordinal))
                {
                    Console.WriteLine($"Isolated exception labels [{Labels(line)}]");
                }
            }
        }
    }

    private static readonly string[] Extra =
        [
            "PinnedExecutable.Hold", "ShellTool.Pin", "ChildCommand.Start", "NodeRefusals.For", "WorkspaceHandle.DirectoryPath", "ShellInvocation.Binding", "File.OpenHandle", "File.OpenRead", "FileStream", "ChildEnvironmentBlock", "ReadAllText", "CreateDirectory", "FileSystem", "SafeFileHandle", "OpenExisting", "LoadFromAssemblyPath", "FileVersionInfo", "DriveInfo", "File.ReadAll", "Process.Start",
            "vm-source", "powershell.exe", "pwsh.exe", "cmd.exe", "WindowsPowerShell", "System32", "SysWOW64",
            "node.exe", "Program Files", "AppData", "ag1s-refusals", ".config", ".dll", "device", ".cmd", ".exe",
            "Users", "programdata", "TEMP", "AppContainerNamedObjects", "HostControl", "toolhost", "worktree",
            "packages", "sandbox", "WindowsApps", "home", "config.json", "workspace", "file handle", "ag1s-", "Windows Kits",
            "exited", "exit code", "exitCode", "stopped", "could not start", "Shell", "Powershell", "pwsh", "Get-ChildItem",
        "CommandNotFound", "Microsoft.PowerShell.Management", "Import-Module", "Failed to load", "ImportModule", "file that was pinned",
        "module", "TypeInitialization", "UnauthorizedAccess", "RuntimeException", "initializing", "Win32Exception", "Win32 error",
        "SessionState", "host process", "System.Management.Automation", "ConstrainedLanguage", "refused", "interpreter", "policy",
        "FileNotFound", "access to the path", "dotnet", "restricted", "denied", "standard output", "failed to create",
        "ci-entry", "ci-tools", "ci-config", "ci-sandbox", "ci-workspace", "ci-runner", "ci-serve", "ci-refused",
            "GetFileInformationByHandleEx", "GetFinalPathNameByHandle", "OpenDirectoryByPath", "FileIdInfo", "FileAttributeTagInfo",
            "was granted as workspace", "could not be opened", "not the directory", "ci-filelocked", "ci-released",
            "ci-directorylocked", "ci-selfdelete", "ci-swap", "ci-ownfile", "ci-executable",
            "ci-library", "ci-folder", "ci-manifest", "error 0.", "error 1.",
            "error 2.", "error 3.", "error 5.", "error 6.", "error 8.",
            "error 13.", "error 15.", "error 21.", "error 32.", "error 33.",
            "error 50.", "error 53.", "error 57.", "error 67.", "error 87.",
            "error 122.", "error 123.", "error 145.", "error 161.", "error 183.",
            "error 203.", "error 206.", "error 234.", "error 267.", "error 299.",
            "error 317.", "error 534.", "error 995.", "error 1008.", "error 1114.",
            "error 1168.", "error 1300.", "error 1314.", "error 1326.", "error 1355.",
            "error 1460.", "error 1920.", "error 4390.",
            "ci-malformed", "Unhandled exception", "Exception", "System.Type", "OutOfMemory", "ArgumentException", "InvalidOperationException", "workspace",
            "volume", "InvalidDataException", "NativeAOT", "module", "not a valid", "wrong", "access", "denied",
            "path", "FileNotFoundException", "not found", "identity", "Failed", "System.IO", "rules", "ToolHostConfig",
            "grant", "FileId", "require", "version", "globalization", "FrameProtocol", "server", "Method",
            "endpoint", "stale", "handle", "initialization", "COMException", "ag1s-host.exe", "ag1s-toolhost.exe", "ag1s-desktop.exe",
            "ag1s-setup.exe", "ag1s-probe.exe", "ag1s-journal.exe", "ag1s.exe", "ci-shortcut", "ci-delete", "ci-data", "ci-exit",
            "ci-wait", "not authorized", "did not complete", "0x8007007f", "0xc000001d", "0xc0000022", "0xc0000094", "0xc000000d",
            "0xc0000139", "0xc0000374", "0xe0434352", "0x80000003", "0xC00000FD", "0xC000060A", "0xC000013A", "0xC000012F",
            "0xC0000428", "0xc000014b", "0xc0000006", "0xc0000034", "0xC000007b", "0x00000000", "0x00000001", "0x00000002",
            "0x00000003", "0x00000004", "0x00000005", "0x00000007", "0x00000008", "0x00000009", "0x0000000a", "0x0000000b",
            "0x0000001f", "0x00000020", "0x00000057", "0x0000007b", "0x0000007e", "0x0000007f", "0x000000c1", "0x000000ff",
        ];

    // Only labels from this fixed list make it into the test report. Never return any of the input.
    private static readonly string[] Known =
        [
            "TicketConsumed", "TicketVoided", "AuthorityException", "ContainmentException", "ToolException",
            "Win32Exception", "InvalidOperationException", "NullReferenceException", "NotSupportedException", "UnauthorizedAccessException",
            "PlatformNotSupportedException", "OverflowException", "InvalidDataException", "FormatException", "IOException",
            "ArgumentException", "IndexOutOfRangeException", "FileNotFoundException", "TypeInitializationException", "OperationCanceledException",
            "TaskCanceledException", "ArgumentOutOfRangeException", "ArgumentNullException", "ObjectDisposedException", "TimeoutException",
            "KeyNotFoundException", "DirectoryNotFoundException", "DllNotFoundException", "EntryPointNotFoundException", "InvalidCastException",
            "EndOfStreamException", "AggregateException", "BadImageFormatException", "MarshalDirectiveException", "JsonException",
            "MissingMethodException", "NotImplementedException", "CryptographicException", "IpcException", "SecurityException",
            "JournalException", "Object reference", "is not a valid", "already exists", "Cannot access",
            "Incompatible", "cannot be used", "cannot write", "must be", "outside",
            "invalid", "unsupported", "too large", "unavailable", "HostKernel",
            "OperationExecutor", "StartAsync", "RunAsync", "ExecuteAsync", "SettleAsync",
            "LaunchAsync", "DispatchAsync", "InvokeAsync", "PrepareAsync", "ConnectAsync",
            "GetOrStart", "Handshake", "ToolHostConnection", "AppContainerLauncher", "WindowStation",
            "CreateProcessAsUser", "LoadUserProfile", "ToolHostConfig", "WindowsVault", "Deployment",
            "Containment", "AclWorkspace", "GrantStore", "VolumeSerial", "System.Buffers",
            "System.Text.Json", "CreateAndVerify", "GrantOfAsync", "AppContainer", "SandboxRoom",
            "System.Resources", "DeleteProfiles", "Tools.Request", "Frames", "IpcBody",
            "JournalReader", "Sqlite", "Convert", "MoveNext", "Bare",
            "Resolve", "Policy", "CapabilityNames", "FolderContainers", "ContainerProfiles",
            "HostUninstall", "Revoke", "GrantPlan", "ProcessStartInfo", "Launcher",
            "host.uninstall", "ag1-ci-tool", "ERROR", "0x80004005", "0x80070020",
            "0x800700b7", "0x8007010b", "0x80070006", "0x8007007e", "0x80070490",
            "0x80070005", "0x80070002", "0x80070003", "0x80070057", "0x80131500",
            "0x800700ce", "0x8007000e", "0x80070522", "0x80070008", "0x8007052e",
            "0x80070032", "0xc0000135", "0xc0000142", "0xc0000005", "0xc000007b",
            "0xc0000409", "0x80131534",
            "AG1-GEN-001", "AG1-VAL-001", "AG1-VAL-002", "AG1-VAL-003", "AG1-VAL-004", "AG1-VAL-005",
            "AG1-CJ-001", "AG1-CJ-002", "AG1-CJ-003", "AG1-CJ-004", "AG1-CJ-005", "AG1-CJ-006",
            "AG1-CJ-007", "AG1-AUT-001", "AG1-AUT-002", "AG1-AUT-003", "AG1-AUT-004", "AG1-AUT-005",
            "AG1-AUT-011", "AG1-AUT-012", "AG1-AUT-013", "AG1-AUT-014", "AG1-AUT-015", "AG1-AUT-016",
            "AG1-JRN-001", "AG1-JRN-002", "AG1-JRN-003", "AG1-JRN-004", "AG1-JRN-005", "AG1-JRN-006",
            "AG1-JRN-007", "AG1-JRN-008", "AG1-JRN-009", "AG1-JRN-010", "AG1-JRN-011", "AG1-JRN-012",
            "AG1-JRN-013", "AG1-JRN-014", "AG1-JRN-015", "AG1-JRN-016", "AG1-JRN-017", "AG1-JRN-018",
            "AG1-JRN-019", "AG1-JRN-020", "AG1-JRN-021", "AG1-JRN-022", "AG1-JRN-023", "AG1-BLB-001",
            "AG1-BLB-002", "AG1-BLB-003", "AG1-IPC-001", "AG1-IPC-002", "AG1-IPC-003", "AG1-IPC-004",
            "AG1-IPC-005", "AG1-IPC-006", "AG1-IPC-007", "AG1-IPC-008", "AG1-IPC-009", "AG1-IPC-010",
            "AG1-CNT-001", "AG1-CNT-002", "AG1-CNT-003", "AG1-CNT-004", "AG1-CNT-005", "AG1-CNT-006",
            "AG1-CNT-007", "AG1-CNT-008", "AG1-CNT-009", "AG1-CNT-011", "AG1-CNT-012", "AG1-GRT-001",
            "AG1-GRT-002", "AG1-GRT-003", "AG1-GRT-004", "AG1-PTH-001", "AG1-PTH-002", "AG1-PTH-003",
            "AG1-PTH-004", "AG1-PTH-005", "AG1-PTH-006", "AG1-PTH-007", "AG1-PTH-008", "AG1-PTH-009",
            "AG1-PTH-010", "AG1-PTH-011", "AG1-PTH-012", "AG1-TOL-001", "AG1-TOL-002", "AG1-TOL-003",
            "AG1-TOL-004", "AG1-TOL-005", "AG1-TOL-006", "AG1-TOL-007", "AG1-TOL-008", "AG1-TOL-009",
            "AG1-TOL-010", "AG1-TOL-011", "AG1-TOL-012", "AG1-TOL-013", "AG1-TOL-014", "AG1-TOL-015",
            "AG1-TOL-016", "AG1-TOL-017", "AG1-TOL-018", "AG1-TOL-019", "AG1-TOL-020", "AG1-TOL-021",
            "AG1-TOL-022", "AG1-TOL-023", "AG1-TOL-024", "AG1-TOL-025", "AG1-TOL-026", "AG1-TOL-027",
            "AG1-TOL-028", "AG1-GOL-001", "AG1-GOL-003", "AG1-GOL-004", "AG1-GOL-005", "AG1-GOL-006",
            "AG1-SUB-001", "AG1-SUB-002", "AG1-SUB-003", "AG1-GRD-001", "AG1-UND-001", "AG1-POL-001",
            "AG1-POL-002", "AG1-POL-003", "AG1-PRV-001", "AG1-PRV-002", "AG1-PRV-003", "AG1-PRV-004",
            "AG1-PRV-005", "AG1-PRV-006", "AG1-PRV-007", "AG1-PRV-008", "AG1-PRV-009", "AG1-PRV-010",
            "AG1-PRV-011", "AG1-PRV-012", "AG1-PRV-013", "AG1-PRV-014", "AG1-PRV-015", "AG1-VLT-001",
            "AG1-VLT-002", "AG1-PRV-016", "AG1-PRV-017", "AG1-PRV-018", "AG1-PRV-019", "AG1-PRV-020",
            "AG1-PRV-021", "AG1-PRV-022", "AG1-PRV-023", "AG1-PRV-024", "AG1-CTX-001", "AG1-CTX-002",
            "AG1-CTX-003", "AG1-CTX-004", "AG1-EGR-001", "AG1-EGR-002", "AG1-EGR-003", "AG1-EGR-004",
            "AG1-EGR-005", "AG1-EGR-006", "AG1-EGR-007", "AG1-EGR-008", "AG1-EGR-009", "AG1-EGR-010",
            "AG1-EGR-011", "AG1-EGR-012", "AG1-MCP-001", "AG1-MCP-002", "AG1-MCP-003", "AG1-MCP-004",
            "AG1-MCP-005", "AG1-MCP-006", "AG1-MCP-007", "AG1-MCP-008", "AG1-MCP-009", "AG1-MCP-010",
            "AG1-MCP-011", "AG1-MCP-012", "AG1-MCP-013", "AG1-MCP-014", "AG1-MCP-015", "AG1-MCP-016",
            "AG1-MCP-017", "AG1-MCP-018", "AG1-MCP-019", "AG1-MCP-020", "AG1-MCP-021", "AG1-MCP-022",
            "AG1-MCP-023", "AG1-MCP-024", "AG1-MCP-025", "AG1-MCP-026", "AG1-MCP-027", "AG1-GH-001",
            "AG1-GH-002", "AG1-GH-003", "AG1-GH-004", "AG1-GH-005", "AG1-GH-006", "AG1-GH-007",
            "AG1-GH-008", "AG1-GH-009", "AG1-GH-010", "AG1-GH-011", "AG1-GH-012", "AG1-TRN-001",
            "AG1-LOC-001", "AG1-LOC-002", "AG1-LOC-003", "AG1-LOC-004", "AG1-LOC-005", "AG1-LOC-006",
            "AG1-LOC-007", "AG1-USG-001", "AG1-USG-002", "AG1-SKL-001", "AG1-SKL-002", "AG1-SKL-003",
            "access is denied", "Access denied", "permission denied", "could not be found", "not find", "too long",
            "not granted", "invalid parameter", "parameter is incorrect", "CreateProcess", "AppContainer", "CreateDesktop",
            "CreateJobObject", "SetInformationJobObject", "AssignProcessToJobObject", "read back", "sandbox", "container profile",
            "not run", "no usable id", "not reached", "only", "cancelled", "timed out",
            "did not answer", "time limit", "stopped", "host refused", "not permitted", "not allowed",
            "could not start", "could not be started", "denied", "approval", "connect", "the tool host ended",
            "protocol", "channel", "broke", "before it answered", "Windows error", "Win32",
            "exit code", "load", "path", "toolchain", "workspace", "The Host did not undo",
            "The Host revoked", "The Host could not", "data directory", "credential", "vault", "key(s)",
            "read-only", "DeleteAppContainerProfile", "profile", "exited", "0x80070005", "0x80070002",
            "0x80070003", "0x80070057", "invalid handle", "exception", "unable", "error 5",
            "error 2", "error 3", "error 87", "name is invalid", "locked", "wrong",
            "conflict", "NTFS", "Windows could not", "expectRequestDigest", "digest", "policy",
            "offline", "cannot open", "failed", "not installed", "in use", "not available",
            "needs", "missing", "run as", "denied by", "no such", "security",
            "ACL", "grant", "operation", "was refused", "refusal", "tool host",
            "service", "control", "not supported", "user", "startup", "system",
            "ambiguous",
        ];

    internal static string Labels(string text) =>
        string.Join(", ", Known.Concat(Extra).Where(key => text.Contains(key, StringComparison.OrdinalIgnoreCase)));

    private static string FileState(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists)
        {
            return Missing;
        }

        ReadOnlySpan<byte> expected = "# Notes\n\nTally is a small calculator library.\n"u8;
        return file.Length == expected.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(expected) ? Ok : "incorrect";
    }

    private static void ReadResult(string path, string[] tasks)
    {
        // This journal is new for the sample. It also holds raw file bytes, console output and request data.
        // A result for this tiny workspace fits well within the bound. Larger blobs cannot prove a pass.
        if (new FileInfo(path).Length > 256 * 1024)
        {
            return;
        }

        byte[] data = File.ReadAllBytes(path);
        if (data is not [(byte)'{', ..])
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(data);
            JsonElement message = document.RootElement;
            if (!message.TryGetProperty("role", out JsonElement role) || role.ValueKind is not JsonValueKind.String || !role.ValueEquals("tool-result") ||
                !message.TryGetProperty("toolCallId", out JsonElement id) || id.ValueKind is not JsonValueKind.String)
            {
                return;
            }

            int slot = id.GetString() switch { "c1" => 0, "c2" => 1, "c3" => 2, _ => -1 };
            if (slot >= 0)
            {
                bool success = message.TryGetProperty("isError", out JsonElement error) && error.ValueKind is JsonValueKind.False;
                tasks[slot] = tasks[slot] is not Missing ? "ambiguous" : success ? Ok : $"failed [{Labels(message.GetRawText())}]";
            }
        }
        catch (JsonException)
        {
            // Non-JSON output provides no evidence of a successful call.
        }
    }
}
