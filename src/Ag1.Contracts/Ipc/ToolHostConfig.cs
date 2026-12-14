using System.Globalization;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Json;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Tools;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// What the Host tells a tool host when it starts it, as one command-line argument: which workspace to open
/// and prove the identity of, which tier it runs in, and the interpreters pinned for the session. Nothing here
/// is secret.
/// </summary>
/// <param name="WorkspaceId">The workspace.</param>
/// <param name="RootPath">The path of its root as it was granted.</param>
/// <param name="VolumeSerial">The serial number of the volume the root is on.</param>
/// <param name="FileId">The root's 128-bit file id, as 32 hex digits.</param>
/// <param name="Tier">The tier the tool host was started in.</param>
/// <param name="Contained">
/// Whether the tool host is alone with its own children in a job, as it is when the launcher started it. Only
/// then may it end every other process of that job to stop a command.
/// </param>
/// <param name="Interpreters">The interpreters of the <c>shell</c> tool, resolved and hashed by the Host.</param>
public sealed record ToolHostConfig(
    WorkspaceId WorkspaceId,
    string RootPath,
    ulong VolumeSerial,
    string FileId,
    ContainmentTier Tier,
    bool Contained,
    IReadOnlyList<InterpreterIdentity> Interpreters)
{
    /// <summary>The name of the command-line option that carries the configuration.</summary>
    public const string Option = "--config";

    /// <summary>The grant this configuration describes, as far as opening the workspace needs it.</summary>
    /// <exception cref="FrameProtocolException">The file id is not 32 hex digits.</exception>
    public WorkspaceGrant ToGrant() =>
        FileId.Length == 32 && UInt128.TryParse(FileId, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out UInt128 fileId)
            ? new WorkspaceGrant(WorkspaceId, RootPath, VolumeSerial, fileId, string.Empty, string.Empty, string.Empty, string.Empty)
            : throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The tool host configuration does not name a file id.");

    /// <summary>The configuration for a granted workspace.</summary>
    public static ToolHostConfig For(WorkspaceGrant grant, ContainmentTier tier, bool contained, IReadOnlyList<InterpreterIdentity> interpreters) =>
        new(grant.WorkspaceId, grant.RootPath, grant.VolumeSerial, grant.FileId.ToString("x32", CultureInfo.InvariantCulture), tier, contained, interpreters);

    /// <summary>The configuration as the value of <see cref="Option"/>: base64 of its JSON.</summary>
    public string ToArgument() => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this, IpcJsonContext.Default.ToolHostConfig));

    /// <summary>Reads the value of <see cref="Option"/>.</summary>
    /// <exception cref="FrameProtocolException">The value is not a configuration.</exception>
    public static ToolHostConfig FromArgument(string argument)
    {
        byte[] json = new byte[(argument.Length / 4 * 3) + 3];
        if (!Convert.TryFromBase64String(argument, json, out int written))
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The tool host configuration is not base64.");
        }

        try
        {
            ToolHostConfig config = JsonSerializer.Deserialize(json.AsSpan(0, written), IpcJsonContext.Default.ToolHostConfig)
                ?? throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The tool host configuration is null.");
            _ = config.ToGrant();
            return config.Tier is ContainmentTier.ReadOnly or ContainmentTier.Write or ContainmentTier.WriteNet or ContainmentTier.HostControl && config.RootPath.Length > 0
                ? config
                : throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The tool host configuration names no tier or no root.");
        }
        catch (JsonException error)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, $"The tool host configuration does not match its schema: {Encoding.UTF8.GetString(json, 0, Math.Min(written, 80))}", error);
        }
    }
}
