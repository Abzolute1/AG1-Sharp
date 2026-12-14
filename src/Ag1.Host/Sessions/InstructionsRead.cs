using Ag1.Contracts.Ipc;
using Ag1.Kernel;

namespace Ag1.Host.Sessions;

/// <summary>What was found of a workspace's project instructions (2026-12-10).</summary>
/// <param name="Found">The file as read: its name, first bytes and size, and what the Kernel makes of them.</param>
internal sealed record InstructionsRead(InstructionsFile Found)
{
    /// <summary>The file's name as the folder holds it.</summary>
    public string File => Found.File;

    /// <summary>Its size in bytes.</summary>
    public long Bytes => Found.Bytes;

    /// <summary>Why the model is given nothing of the file, in plain words; null when it is given the file.</summary>
    public string? Problem => Found.Problem;

    /// <summary>The file as a client is told of it.</summary>
    public InstructionsBody Body => new(File, Bytes, Found.SentBytes, Found.IsLoaded ? null : Problem ?? "it could not be read");
}
