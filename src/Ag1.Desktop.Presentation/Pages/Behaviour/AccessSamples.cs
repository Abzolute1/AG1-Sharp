using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Policy;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The scripted answers of Access: the policy at Ask for permission, two folders the model may work in and two toolchains; a change of
/// level is kept, as if confirmed in the approval sheet.
/// </summary>
public static class AccessSamples
{
    /// <summary>The folders.</summary>
    public static WorkspaceListBody Folders { get; } = new(
        [
            new WorkspaceInfoBody(new WorkspaceId(1), @"C:\Users\Owner\Code\ag1-sharp"),
            new WorkspaceInfoBody(new WorkspaceId(2), @"C:\Users\Owner\Documents\notes"),
        ],
        [@"C:\Program Files\dotnet", @"C:\Program Files\Git"]);

    /// <summary>Gives <paramref name="calls"/> every answer of Access, keeping a change of level.</summary>
    public static void Install(SampleSettingsCalls calls)
    {
        ArgumentNullException.ThrowIfNull(calls);
        SessionMode mode = SessionMode.Standard;
        _ = calls
            .On<EmptyBody, PolicyBody>(UiMethods.PolicyGet, _ => new PolicyBody(mode, [], "r1"))
            .On<PolicySetBody, PolicyBody>(UiMethods.PolicySet, body =>
            {
                mode = SessionModes.Parse(body.Mode) ?? throw new HostCallException("AG1-TEST-005", "This background service has no level '" + body.Mode + "'");
                return new PolicyBody(mode, [], "r2");
            })
            .On<EmptyBody, WorkspaceListBody>(UiMethods.WorkspaceList, _ => Folders);
    }
}
