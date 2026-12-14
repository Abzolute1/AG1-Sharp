using System.Runtime.InteropServices;
using Ag1.Desktop.Presentation.Shell;
using Windows.Win32;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace Ag1.Desktop;

/// <summary>
/// The taskbar's jump list (P6.4 contract 7; plan revision 94, design notes C38), through the shell's
/// <c>ICustomDestinationList</c>: "Recent workspaces", each entry starting this app with <c>--workspace &lt;id&gt;</c>. An entry
/// the owner removed from the list is not put back. Where Windows refuses the list, the app goes on without it.
/// </summary>
internal static unsafe class JumpListWriter
{
    private const string Category = "Recent workspaces";

    /// <summary>Writes the list of <paramref name="workspaces"/>, latest first.</summary>
    public static void Write(IReadOnlyList<(string WorkspaceId, string Name)> workspaces)
    {
        ArgumentNullException.ThrowIfNull(workspaces);
        string? executable = Environment.ProcessPath;
        if (executable is null)
        {
            return;
        }

        try
        {
            var list = (ICustomDestinationList)new DestinationList();
            list.SetAppID(ShellIntegration.AppUserModelId);
            Guid arrayId = typeof(IObjectArray).GUID;
            list.BeginList(out uint _, &arrayId, out void* removedPointer);
            HashSet<string> removed = Removed((IObjectArray)Take(removedPointer));
            var items = (IObjectCollection)new EnumerableObjectCollection();
            int added = 0;
            foreach ((string id, string name) in workspaces)
            {
                string arguments = RecentWorkspaces.Argument + " " + id;
                if (!removed.Contains(arguments))
                {
                    items.AddObject(Link(executable, arguments, name));
                    added++;
                }
            }

            // An empty category is refused with E_INVALIDARG: with no workspace yet, the list is committed empty. Found by the
            // owner on 2026-11-30, the installed app ending at its first launch on a new journal (plan revision 133).
            if (added > 0)
            {
                list.AppendCategory(Category, (IObjectArray)items);
            }

            list.CommitList();
        }
        catch (Exception refused) when (refused is COMException or ArgumentException or UnauthorizedAccessException or InvalidCastException)
        {
            // A failed HRESULT reaches .NET as the exception its code maps to: E_INVALIDARG as ArgumentException, not COMException.
            // A jump list Windows will not take is not worth failing the app for.
        }
    }

    private static IShellLinkW Link(string executable, string arguments, string name)
    {
        var link = (IShellLinkW)new ShellLink();
        link.SetPath(executable);
        link.SetArguments(arguments);
        link.SetDescription(name);
        link.SetIconLocation(executable, 0);
        var store = (IPropertyStore)link;
        var title = default(PROPVARIANT);
        title.Anonymous.Anonymous.vt = VARENUM.VT_LPWSTR;
        title.Anonymous.Anonymous.Anonymous.pwszVal = (char*)Marshal.StringToCoTaskMemUni(name);
        try
        {
            store.SetValue(PInvoke.PKEY_Title, title);
            store.Commit();
        }
        finally
        {
            // A value not cleared is the shell's own copy's concern: the link keeps what it was given.
            _ = PInvoke.PropVariantClear(ref title);
        }

        return link;
    }

    /// <summary>The object behind a COM pointer the shell handed over, whose reference is then given up.</summary>
    private static object Take(void* pointer)
    {
        try
        {
            return Marshal.GetObjectForIUnknown((nint)pointer);
        }
        finally
        {
            Marshal.Release((nint)pointer);
        }
    }

    /// <summary>The arguments of the entries the owner removed from the list.</summary>
    private static HashSet<string> Removed(IObjectArray removed)
    {
        var arguments = new HashSet<string>(StringComparer.Ordinal);
        char* buffer = stackalloc char[1024];
        removed.GetCount(out uint count);
        for (uint index = 0; index < count; index++)
        {
            Guid linkId = typeof(IShellLinkW).GUID;
            removed.GetAt(index, &linkId, out void* itemPointer);
            if (Take(itemPointer) is IShellLinkW link)
            {
                link.GetArguments(new Windows.Win32.Foundation.PWSTR(buffer), 1024);
                arguments.Add(new string(buffer));
            }
        }

        return arguments;
    }
}
