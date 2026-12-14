using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Ipc;

/// <summary>Constants of the IPC protocol.</summary>
public static class IpcProtocol
{
    /// <summary>The protocol name carried in every hello.</summary>
    public const string Name = "ag1s-ipc";

    /// <summary>The only protocol version that exists.</summary>
    public const int Version = 1;

    /// <summary>The role of an interactive AG1 Sharp client; may send every method.</summary>
    public const string OwnerRole = "owner";

    /// <summary>The role of a script or other non-interactive client; can never answer an approval.</summary>
    public const string AutomationRole = "automation";

    /// <summary>The role of the Host on the channel to a tool host.</summary>
    public const string HostRole = "host";

    /// <summary>The role of a tool host on the channel to the Host.</summary>
    public const string ToolHostRole = "toolhost";

    /// <summary>The number of random bytes in a handshake nonce.</summary>
    public const int NonceByteLength = 32;

    /// <summary>How long each side has to send its hello.</summary>
    public static readonly TimeSpan HelloTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How long a tool host the Host has just launched has for its hello, its process's start included (plan revision 100,
    /// design notes C44): a .NET runtime starting inside an AppContainer on a loaded machine takes seconds.
    /// </summary>
    public static readonly TimeSpan ToolHostStartTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The versions this build speaks, highest first.</summary>
    public static IReadOnlyList<int> SupportedVersions { get; } = [Version];

    /// <summary>
    /// The name of the Host's pipe for a user (design spec ADR-03): <c>ag1s-host-</c> and 16 hex digits
    /// derived from the user's SID. A Host that keeps its data somewhere other than the user's default place
    /// has a pipe of its own, so that it never answers for the default one.
    /// </summary>
    /// <param name="userSid">The user's security identifier in string form.</param>
    /// <param name="dataDirectory">The full path of a data directory other than the default; null for the default.</param>
    public static string PipeName(string userSid, string? dataDirectory = null)
    {
        string identity = dataDirectory is null ? userSid : userSid + "\n" + dataDirectory.TrimEnd('\\', '/').ToUpperInvariant();
        return "ag1s-host-" + Convert.ToHexStringLower(Sha256Digest.Compute(System.Text.Encoding.UTF8.GetBytes(identity)).ToArray().AsSpan(0, 8));
    }
}
