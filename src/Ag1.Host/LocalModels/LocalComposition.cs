using Ag1.Domain.Ports;
using Ag1.Security.Windows.Machine;

namespace Ag1.Host.LocalModels;

/// <summary>
/// What a test composes local models with in place of this PC and the network. The installed Host is composed with none: this PC's
/// specification as Windows reports it, the Host's one egress, the user's <c>models</c> folder and the disks' real free space.
/// </summary>
/// <param name="Machine">This PC's specification.</param>
/// <param name="Egress">Where downloads go: a stand-in release server.</param>
/// <param name="DownloadFolder">Where a downloaded model goes when no folder is watched.</param>
/// <param name="FreeSpace">The free bytes of the disk that holds a path.</param>
/// <param name="LocalServerFile">The desktop's <c>local-server.txt</c> to read once into the library; null for the installed Host's own.</param>
internal sealed record LocalComposition(
    Func<MachineFacts>? Machine = null,
    IEgressClient? Egress = null,
    string? DownloadFolder = null,
    Func<string, long>? FreeSpace = null,
    string? LocalServerFile = null);
