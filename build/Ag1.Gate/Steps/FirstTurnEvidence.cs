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
                tasks[slot] = tasks[slot] is not Missing ? "ambiguous" : success ? Ok : "failed";
            }
        }
        catch (JsonException)
        {
            // Non-JSON output provides no evidence of a successful call.
        }
    }
}
