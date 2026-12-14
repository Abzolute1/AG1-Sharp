using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;

namespace Ag1.Testing.Tools;

/// <summary>
/// The scripted tool host's internal <c>restore</c> (plan revision 50, U3), as the real one answers: the file is put
/// back, or removed without content, only while it is exactly what the change left.
/// </summary>
internal static class ScriptedRestore
{
    public static ToolHostResult Run(ScriptedToolHost host, ScriptedCall call)
    {
        string path = call.Text("path")!;
        string? content = call.Text("contentBase64") is { } encoded ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded)) : null;
        Sha256Digest? now = host.Files.TryGetValue(path, out string? current) ? ScriptedToolHost.DigestOf(current) : null;
        if (now is not { } found || !string.Equals(ScriptedToolHost.Hex(found), call.Text("expectedSha256"), StringComparison.Ordinal))
        {
            return ScriptedToolHost.Failed(call, ErrorCodes.PathCasMismatch, $"'{path}' is not in the state the call expects; nothing was changed.", new TargetChange(path, now, After: null));
        }

        if (content is null)
        {
            host.Files.Remove(path);
        }
        else
        {
            host.Files[path] = content;
        }

        var target = new TargetChange(path, found, content is null ? null : ScriptedToolHost.DigestOf(content));
        return ScriptedToolHost.Succeeded(call, content is null ? "{\"removed\":true,\"bytes\":0}" : "{\"removed\":false,\"bytes\":1}", EffectCertainty.Committed, target);
    }
}
