using Ag1.Host.Pipes;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Desktop.UiTests.Support;

/// <summary>
/// The UI tests' Host's rule for roles (plan revision 82, C27): the built <c>ag1s-desktop.exe</c> is judged by the Host's own
/// verifier, which holds it, so an unseen window is <c>automation</c> as it would be anywhere; the test's own clients in this
/// process are given the role they ask for, as <c>FixedVerifier</c> gives it.
/// </summary>
internal sealed class AppRuleVerifier : IClientVerifier, IDisposable
{
    private readonly InstalledClientVerifier _installed = new(Path.GetDirectoryName(DesktopApp.Executable())!, Environment.ProcessPath!);

    public RoleDecision Decide(string requestedRole, ConnectedClient? client) =>
        client?.ImagePath is { } image && string.Equals(Path.GetFileName(image), Ag1.Contracts.Ipc.HostEnvironment.DesktopExecutable, StringComparison.OrdinalIgnoreCase)
            ? _installed.Decide(requestedRole, client)
            : new RoleDecision(requestedRole, null);

    public void Dispose() => _installed.Dispose();
}
