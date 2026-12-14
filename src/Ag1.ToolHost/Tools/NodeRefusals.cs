using System.Security.Cryptography;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Containment;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// How a contained tool host learns that the preload refused something during a command, whatever the command did with its output
/// (2026-12-10: the run's model filtered or redirected the failure away and was told nothing). Each command gets a file of its own,
/// new for each, in this process's temporary folder, which its Node processes already write to; its path is passed in
/// <see cref="NodeSandbox.RefusalsVariable"/>, and the file is read and removed when the command has ended. A tool host with the
/// user's full rights installs no preload and has none.
/// </summary>
internal sealed class NodeRefusals
{
    private NodeRefusals(string path)
    {
        Path = path;
        Variables = new Dictionary<string, string>(StringComparer.Ordinal) { [NodeSandbox.RefusalsVariable] = path };
    }

    /// <summary>The file the command's Node processes append a line to for each refusal.</summary>
    public string Path { get; }

    /// <summary>What the command is started with besides the environment it inherits.</summary>
    public IReadOnlyDictionary<string, string> Variables { get; }

    /// <summary>A new file for one command of a tool host that installed the preload; null for any other.</summary>
    public static NodeRefusals? For(ToolHostConfig config) =>
        config.Contained && config.Tier != ContainmentTier.HostControl
            ? new NodeRefusals(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ag1s-refusals-" + RandomNumberGenerator.GetHexString(32, lowercase: true) + ".txt"))
            : null;

    /// <summary>What was recorded, the file removed after it is read.</summary>
    public NodeRefusal Take()
    {
        string text;
        try
        {
            text = File.ReadAllText(Path);
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException)
        {
            // Never written: nothing was refused.
            return NodeRefusal.None;
        }

        try
        {
            File.Delete(Path);
        }
        catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
        {
            // Left in this process's temporary folder; nothing reads it again.
        }

        return text.Split('\n').Any(static line => string.Equals(line.Trim(), "lost", StringComparison.Ordinal)) ? NodeRefusal.Lost
            : string.IsNullOrWhiteSpace(text) ? NodeRefusal.None
            : NodeRefusal.Refused;
    }
}
