using Ag1.Contracts.Events;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Testing.Journals;

namespace Ag1.Journal.Tests.Support;

/// <summary>Sample workspace-stream payloads and a way to append them, shared by the schema-2 tests.</summary>
internal static class WorkspaceEvents
{
    public const string ReadSid = "S-1-15-3-1024-10";
    public const string WriteSid = "S-1-15-3-1024-11";
    public const string ToolchainSid = "S-1-15-3-1024-12";
    public const string Sddl = "O:BAG:BAD:(A;;FA;;;BA)";
    public const string ToolchainPath = @"C:\tools\dotnet";

    public static WorkspaceGranted Granted(WorkspaceId workspace) => new(
        @"C:\work\repo",
        "00000000cafef00d",
        "0000000000000000000000000000beef",
        ReadSid,
        WriteSid,
        CapabilityNames.Profile(workspace),
        Sddl);

    public static ContainmentLaunched Launched(int pid = 4321) => new(
        new SessionId(9),
        pid,
        ContainmentTier.ReadOnly,
        [ReadSid, ToolchainSid],
        JobLimits.For(ResourceCaps.DefaultFor(ContainmentTier.ReadOnly)),
        @"C:\Windows\System32\cmd.exe",
        Sha256Digest.Compute("exe"u8),
        ExecutableVolumeSerial: "00000000c0dec0de",
        ExecutableFileId: "000000000000000000000000000e5e00",
        ExecutableSize: 289_792);

    /// <summary>A launch as written before plan revision 13: without the executable's volume serial, file id and size.</summary>
    public static ContainmentLaunched LaunchedBeforeRevision13(int pid = 4321) =>
        Launched(pid) with { ExecutableVolumeSerial = null, ExecutableFileId = null, ExecutableSize = null };

    /// <summary>Appends <paramref name="payloads"/> as one batch at the workspace stream's current version.</summary>
    public static async Task<AppendReceipt> AppendAsync(TempJournal journal, IJournalWriter writer, WorkspaceId workspace, params EventPayload[] payloads)
    {
        StreamId stream = StreamId.ForWorkspace(workspace);
        StreamVersion version;
        await using (JournalReader reader = journal.OpenReader())
        {
            version = await reader.GetStreamVersionAsync(stream, TestContext.Current.CancellationToken);
        }

        NewEvent[] events = [.. payloads.Select(payload => EventRegistry.CreateEvent(EventId.New(journal.Ids), payload))];
        return await writer.AppendAsync(new AppendBatch(stream, version, events), TestContext.Current.CancellationToken);
    }
}
