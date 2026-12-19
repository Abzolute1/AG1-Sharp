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
        }

        return exitCode == 0 && file is Ok && tasks.All(static task => task is Ok)
            ? null
            : $"ag1s run p3-first-turn exited {exitCode}. NOTES.md {file}, read {tasks[0]}, shell {tasks[1]}, write {tasks[2]}.";
    }


    // Only labels from this fixed list make it into the test report. Never return any of the input.
    internal static string Labels(string text)
    {
        string[] known =
        [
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
        return string.Join(", ", known.Where(key => text.Contains(key, StringComparison.OrdinalIgnoreCase)));
    }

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
