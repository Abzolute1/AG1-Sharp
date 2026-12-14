using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ports;
using Ag1.Host.Sessions;
using Ag1.Kernel.Memory;

namespace Ag1.Host.Pipes;

/// <summary>
/// The owner's memory methods (owner memory of 2026-12-12), and with them the methods the router answers last, the skills'. Every memory
/// method is owner only: the router refuses any other connection before it reaches here. Kept apart from the router, which is long enough.
/// </summary>
internal static class MemoryRequests
{
    /// <summary>Whether <paramref name="method"/> is one only the owner's connection may send, of the methods answered here.</summary>
    public static bool OwnerOnly(string method) =>
        SkillMethods.OwnerOnly.Contains(method, StringComparer.Ordinal) || MemoryMethods.All.Contains(method, StringComparer.Ordinal);

    /// <summary>Answers a memory method, or hands any other to the skills' methods.</summary>
    public static async Task<JsonElement> DispatchAsync(SessionDirectory sessions, IJournalWriter writer, IJournalReader reader, string method, Envelope request, CancellationToken cancellationToken)
    {
        if (!MemoryMethods.All.Contains(method, StringComparer.Ordinal))
        {
            return await Skills.SkillRequests.DispatchAsync(sessions.Models?.Skills, method, request, cancellationToken).ConfigureAwait(false);
        }

        var memory = new OwnerMemory(writer, reader, sessions.Blobs, sessions.Time, new UuidV7IdSource(sessions.Time));
        MemoryListBody answered = method switch
        {
            MemoryMethods.List => await ListAsync(memory, IpcBody.Decode<MemoryScopeBody>(request.Body), cancellationToken).ConfigureAwait(false),
            MemoryMethods.Add => await memory.AddAsync(IpcBody.Decode<MemoryAddBody>(request.Body), cancellationToken).ConfigureAwait(false),
            MemoryMethods.Edit => await memory.EditAsync(IpcBody.Decode<MemoryEditBody>(request.Body), cancellationToken).ConfigureAwait(false),
            MemoryMethods.Archive => await memory.ArchiveAsync(IpcBody.Decode<MemoryRefBody>(request.Body), restore: false, cancellationToken).ConfigureAwait(false),
            MemoryMethods.Restore => await memory.ArchiveAsync(IpcBody.Decode<MemoryRefBody>(request.Body), restore: true, cancellationToken).ConfigureAwait(false),
            _ => await memory.DeleteAsync(IpcBody.Decode<MemoryRefBody>(request.Body), cancellationToken).ConfigureAwait(false),
        };
        return IpcBody.Encode(answered);
    }

    private static Task<MemoryListBody> ListAsync(OwnerMemory memory, MemoryScopeBody scope, CancellationToken cancellationToken) =>
        memory.ListAsync(scope.WorkspaceId, scope.Archived ?? true, cancellationToken);
}
