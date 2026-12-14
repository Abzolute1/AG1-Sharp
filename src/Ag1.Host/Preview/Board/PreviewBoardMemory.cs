using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Host.Preview.Board;

/// <summary>
/// Where the frames of each mockup board lie and how the owner last looked at it (design spec P9.0b, plan revision 177), kept for each
/// workspace and folder in the data directory, as the sites a folder's previews may load from are (<see cref="PreviewSiteMemory"/>): one
/// small file for each board under <c>preview-boards</c>, written whole to a file beside it and moved into place, so a board is never
/// half kept. A file that cannot be read, or holds a layout out of bounds, is as if there were none.
/// </summary>
internal sealed class PreviewBoardMemory
{
    /// <summary>The folder's name in the data directory.</summary>
    public const string FolderName = "preview-boards";

    private const int MostBytes = 256 * 1024;

    private readonly string _folder;
    private readonly Lock _gate = new();

    public PreviewBoardMemory(string dataDirectory) => _folder = Path.Combine(dataDirectory, FolderName);

    /// <summary>The layout kept for <paramref name="folder"/> of <paramref name="workspace"/>; null when none is.</summary>
    public BoardLayoutBody? Load(WorkspaceId workspace, string folder)
    {
        string path = PathOf(workspace, folder);
        lock (_gate)
        {
            try
            {
                var file = new FileInfo(path);
                if (!file.Exists || file.Length > MostBytes)
                {
                    return null;
                }

                using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
                BoardLayoutBody layout = IpcBody.Decode<BoardLayoutBody>(document.RootElement);
                return BoardLayouts.Problem(layout) is null ? layout : null;
            }
            catch (Exception unread) when (unread is IOException or UnauthorizedAccessException or JsonException or FrameProtocolException)
            {
                return null;
            }
        }
    }

    /// <summary>Keeps <paramref name="layout"/> for <paramref name="folder"/> of <paramref name="workspace"/>, in place of what was.</summary>
    /// <exception cref="ArgumentException">The layout is out of bounds.</exception>
    public void Save(WorkspaceId workspace, string folder, BoardLayoutBody layout)
    {
        if (BoardLayouts.Problem(layout) is { } problem)
        {
            throw new ArgumentException(problem, nameof(layout));
        }

        byte[] bytes = Encoding.UTF8.GetBytes(IpcBody.Encode(layout).GetRawText());
        string path = PathOf(workspace, folder);
        lock (_gate)
        {
            _ = Directory.CreateDirectory(_folder);
            string temporary = path + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
    }

    /// <summary>One file for each workspace and folder, named by a digest of both, so no name of either reaches the file system.</summary>
    private string PathOf(WorkspaceId workspace, string folder)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(TypedId.Format(workspace) + "\n" + folder.ToUpperInvariant()));
        return Path.Combine(_folder, Convert.ToHexStringLower(digest.AsSpan(0, 16)) + ".json");
    }
}
