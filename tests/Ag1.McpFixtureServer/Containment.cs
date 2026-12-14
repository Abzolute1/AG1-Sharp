using System.Runtime.InteropServices;
using System.Security.Principal;

namespace Ag1.McpFixtureServer;

/// <summary>
/// Whether the fixture runs inside an AppContainer (plan revision 105, design notes C4). Outside one, the
/// malicious mode attempts nothing: its attempts would otherwise touch the real machine.
/// </summary>
internal static partial class Containment
{
    private const int TokenIsAppContainer = 29;

    /// <summary>Whether the process's own token is an AppContainer token; false when Windows cannot say.</summary>
    public static bool IsAppContainer()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return GetTokenInformation(identity.Token, TokenIsAppContainer, out int value, sizeof(int), out _) && value != 0;
    }

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(nint token, int informationClass, out int information, int length, out int returned);
}
