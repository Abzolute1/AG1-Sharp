using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of Folders and tools: two granted folders; the .NET SDK allowed, Node.js and Python found, a folder of tools allowed by
/// hand, and a Git install that cannot be allowed as it is. Granting, revoking, allowing and removing change what is listed, as the Host
/// would once the owner approved.
/// </summary>
public static class FolderSamples
{
    /// <summary>The granted folders at first.</summary>
    public static IReadOnlyList<WorkspaceInfoBody> Folders { get; } =
    [
        new(new WorkspaceId(0x0193a1b2_0001), @"C:\Users\Owner\code\my-app"),
        new(new WorkspaceId(0x0193a1b2_0002), @"C:\Users\Owner\Documents\Notes"),
    ];

    /// <summary>The installs found.</summary>
    public static IReadOnlyList<ToolchainCandidateBody> Found { get; } =
    [
        new("dotnet", @"C:\Program Files\dotnet", ToolchainRoles.Programs, Granted: true),
        new("node", @"C:\Program Files\nodejs", ToolchainRoles.Programs, Granted: false),
        new("python", @"C:\Users\Owner\AppData\Local\Programs\Python\Python313", ToolchainRoles.Programs, Granted: false),
        new("git", @"C:\Users\Owner\Documents", ToolchainRoles.Programs, Granted: false, Refusal: "It lies inside your Documents folder, which holds more than Git; move Git to a folder of its own."),
    ];

    /// <summary>Adds the answers of <c>workspace.*</c> and <c>toolchain.*</c> to <paramref name="calls"/>.</summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        var folders = new List<WorkspaceInfoBody>(Folders);
        var allowed = new List<string> { @"C:\Program Files\dotnet", @"C:\tools\protoc" };
        ulong next = 0x0193a1b2_0100;
        WorkspaceListBody Folder()
        {
            lock (folders)
            {
                return new WorkspaceListBody([.. folders]);
            }
        }

        ToolchainListBody Allowed()
        {
            lock (allowed)
            {
                return new ToolchainListBody([.. allowed.Select(static path => new ToolchainBody(path, ToolchainRoles.Programs, [path], EntryAdded: true))]);
            }
        }

        _ = calls.On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => Folder())
            .On<WorkspaceGrantBody, WorkspaceInfoBody>(UiMethods.WorkspaceGrant, body =>
            {
                var granted = new WorkspaceInfoBody(new WorkspaceId(next++), body.Path);
                lock (folders)
                {
                    folders.Add(granted);
                }

                return granted;
            })
            .On<WorkspaceRefBody, EmptyBody>(UiMethods.WorkspaceRevoke, body =>
            {
                lock (folders)
                {
                    _ = folders.RemoveAll(folder => folder.WorkspaceId == body.WorkspaceId);
                }

                return new EmptyBody();
            })
            .On<EmptyBody, ToolchainDetectBody>(UiMethods.ToolchainDetect, _ =>
            {
                lock (allowed)
                {
                    return new ToolchainDetectBody([.. Found.Select(found => found with { Granted = allowed.Contains(found.Path, StringComparer.OrdinalIgnoreCase) })]);
                }
            })
            .On<EmptyBody, ToolchainListBody>(UiMethods.ToolchainList, _ => Allowed())
            .On<ToolchainPathBody, ToolchainListBody>(UiMethods.ToolchainGrant, body =>
            {
                lock (allowed)
                {
                    allowed.Add(body.Path);
                }

                return Allowed();
            })
            .On<ToolchainPathBody, ToolchainListBody>(UiMethods.ToolchainRevoke, body =>
            {
                lock (allowed)
                {
                    _ = allowed.RemoveAll(path => string.Equals(path, body.Path, StringComparison.OrdinalIgnoreCase));
                }

                return Allowed();
            });
    }
}
