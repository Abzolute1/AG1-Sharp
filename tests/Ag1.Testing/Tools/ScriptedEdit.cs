using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;

namespace Ag1.Testing.Tools;

/// <summary>
/// An <c>edit</c> for the scripted tool host's workspace, for tests that look at what an edit left on disk: the same compare-and-swap
/// as <c>write</c>, then each <c>oldText</c> replaced once by its <c>newText</c>; the dry run changes nothing.
/// </summary>
public static class ScriptedEdit
{
    /// <summary>Makes <paramref name="host"/> answer <c>edit</c> by changing its files.</summary>
    public static ScriptedToolHost Edits(this ScriptedToolHost host) => host.On("edit", call => RunAsync(host, call));

    private static async ValueTask<ToolHostResult> RunAsync(ScriptedToolHost host, ScriptedCall call)
    {
        string path = call.Text("path")!;
        if (!host.Files.TryGetValue(path, out string? current))
        {
            return ScriptedToolHost.Failed(call, ErrorCodes.PathNotFound, $"'{path}' does not exist.");
        }

        Sha256Digest before = ScriptedToolHost.DigestOf(current);
        string hex = ScriptedToolHost.Hex(before);
        bool stale = !string.Equals(hex, call.Text("expectedSha256"), StringComparison.Ordinal);
        TargetChange refused = new(path, before, After: null);

        // As the real edit (2026-12-11): a file that changed since the session saw it is edited when each old text occurs exactly once and
        // no edit sets replaceAll, and in the run that changes it only in the state its dry run found (previewedSha256).
        if (stale && (call.Arguments.GetProperty("edits").EnumerateArray().Any(static edit => edit.TryGetProperty("replaceAll", out JsonElement all) && all.ValueKind == JsonValueKind.True)
            || (!call.IsPreview && !string.Equals(call.Text("previewedSha256"), hex, StringComparison.Ordinal))))
        {
            return ScriptedToolHost.Failed(call, ErrorCodes.PathCasMismatch, $"'{path}' is not in the state the call expects; nothing was changed.", refused);
        }

        string changed = current;
        foreach (JsonElement edit in call.Arguments.GetProperty("edits").EnumerateArray())
        {
            string old = edit.GetProperty("oldText").GetString()!;
            int at = changed.IndexOf(old, StringComparison.Ordinal);
            if (at < 0 || (stale && changed.IndexOf(old, at + 1, StringComparison.Ordinal) >= 0))
            {
                return stale
                    ? ScriptedToolHost.Failed(call, ErrorCodes.PathCasMismatch, $"'{path}' is not in the state the call expects; nothing was changed.", refused)
                    : ScriptedToolHost.Failed(call, ErrorCodes.ToolArgumentsInvalid, $"'{old}' is not in '{path}'; nothing was changed.");
            }

            changed = string.Concat(changed.AsSpan(0, at), edit.GetProperty("newText").GetString(), changed.AsSpan(at + old.Length));
        }

        var target = new TargetChange(path, before, ScriptedToolHost.DigestOf(changed));
        if (call.IsPreview)
        {
            return ScriptedToolHost.Succeeded(call, Data(preview: true, changed, stale, call), EffectCertainty.None, target);
        }

        // The file's bytes before it is changed, as the real edit sends them: what an undo puts back.
        byte[] image = System.Text.Encoding.UTF8.GetBytes(current);
        await call.Output.WriteAsync(new ToolOutputChunk("before", image, Seq: 0), call.Cancellation);
        host.Files[path] = changed;
        return ScriptedToolHost.Succeeded(call, Data(preview: false, changed, stale, call), EffectCertainty.Committed, target, [new StreamSummary("before", image.Length, Sha256Digest.Compute(image))]);
    }

    /// <summary>The data the real edit records (its <c>EditData</c>), with <c>changed</c> and <c>expected</c> when the file had changed since the session saw it.</summary>
    private static string Data(bool preview, string changed, bool stale, ScriptedCall call) =>
        "{\"preview\":" + (preview ? "true" : "false") + ",\"bytes\":" + System.Text.Encoding.UTF8.GetByteCount(changed).ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"replacements\":" + call.Arguments.GetProperty("edits").GetArrayLength().ToString(System.Globalization.CultureInfo.InvariantCulture)
        + ",\"diff\":\"\",\"diffTruncated\":false,\"failedEdit\":-1,\"candidates\":[]"
        + (stale ? ",\"changed\":\"applied\",\"expected\":\"" + call.Text("expectedSha256") + "\"" : string.Empty) + "}";
}
