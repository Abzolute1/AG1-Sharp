using System.Runtime.InteropServices;
using Ag1.Security.Windows.Ipc;

namespace Ag1.Security.Windows.Profiles;

/// <summary>
/// Windows' table of the AppContainers that have run in this sign-in: the object directory
/// <c>\Sessions\&lt;session&gt;\AppContainerNamedObjects</c>, which holds one directory per distinct AppContainer SID.
/// <para>
/// Measured on the owner's PC on 2026-12-03 (Windows 11 build 26300, session 1): the directory held 2,238 entries when no new
/// container could start (every <c>CreateProcess</c> in a container without an entry failed with error 1450, while one in a container
/// that had an entry started), 2,239 that evening and 2,238 again an hour later, so an entry can go: which ones, and when, was not
/// determined (no new container could be started to watch one). All of them were AppContainer SIDs (<c>S-1-15-2-…</c>), all of type
/// <c>Directory</c>. 20 belonged to profiles still registered (18 packaged apps, one browser sandbox, one AG1 profile); 2,219 to
/// containers whose profile had been deleted, as AG1's test runs since the last restart deleted theirs (an entry's SID cannot be
/// traced back to a name, so how many were AG1's is inferred, not counted), and those stayed. 54 of the 55 AG1 profiles
/// registered had no entry: a profile alone takes none, the first process started in the container takes one. Deleting the profile
/// frees nothing; signing out of Windows or restarting it empties the table.
/// </para>
/// <para>
/// What is known from public sources: Windows gives each AppContainer in a session a per-session "lowbox number" and an entry that
/// holds its named-object directories and its own atom table (A. Ionescu, "Windows 8 Security and ARM", BreakPoint 2012; M. V. Yason,
/// "Diving into IE10's Enhanced Protected Mode Sandbox", Black Hat Asia 2014; J. Forshaw, "Raising the Dead", Project Zero, 2016).
/// What is not: no Microsoft document or public report found names a limit, says whether it is a count or a memory budget, or says
/// whether it differs between machines. The one figure here is the one measured, which is why the warning comes well before it.
/// </para>
/// </summary>
public static unsafe partial class AppContainerTable
{
    /// <summary>The entries the table held on the owner's PC when no new container could start (2026-12-03).</summary>
    public const int MeasuredFull = 2_238;

    /// <summary>
    /// From how many entries a user is told, about two thirds of <see cref="MeasuredFull"/>: since the limit was measured once on one
    /// machine and may be lower elsewhere, the warning comes with room to spare.
    /// </summary>
    public const int WarnAt = 1_500;

    private const uint DirectoryQuery = 0x0001;
    private const uint CaseInsensitive = 0x0040;
    private const int StatusMoreEntries = 0x0000_0105;
    private const int StatusNoMoreEntries = unchecked((int)0x8000_001A);
    private const int StatusNameNotFound = unchecked((int)0xC000_0034);
    private const int StatusPathNotFound = unchecked((int)0xC000_003A);
    private const int StatusAccessDenied = unchecked((int)0xC000_0022);
    private const int BufferBytes = 1 << 16;
    private const int MaxReads = 4_096;

    /// <summary>The directory of this sign-in's table.</summary>
    public static string DirectoryPath => @"\Sessions\" + UserPipe.CurrentSessionId().ToString(System.Globalization.CultureInfo.InvariantCulture) + @"\AppContainerNamedObjects";

    /// <summary>The container SIDs that have an entry, in upper case; null when the directory cannot be read.</summary>
    public static IReadOnlySet<string>? Entries()
    {
        nint directory = Open(DirectoryPath, out int status);
        if (status != 0)
        {
            return null;
        }

        try
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            byte[] buffer = new byte[BufferBytes];
            uint context = 0;
            fixed (byte* start = buffer)
            {
                for (int read = 0; read < MaxReads; read++)
                {
                    uint returned = 0;
                    int queried = NtQueryDirectoryObject(directory, start, BufferBytes, 0, read == 0 ? (byte)1 : (byte)0, &context, &returned);
                    if (queried == StatusNoMoreEntries)
                    {
                        return names;
                    }

                    if (queried is not (0 or StatusMoreEntries))
                    {
                        return null;
                    }

                    var entries = (DirectoryEntry*)start;
                    for (int index = 0; entries[index].Name.Length > 0; index++)
                    {
                        names.Add(new string(entries[index].Name.Buffer, 0, entries[index].Name.Length / sizeof(char)));
                    }
                }
            }

            return null;
        }
        finally
        {
            _ = NtClose(directory);
        }
    }

    /// <summary>
    /// Whether the container <paramref name="containerSid"/> has an entry in this sign-in, so that a process may start in it however
    /// full the table is; null when that cannot be told.
    /// </summary>
    public static bool? HasEntry(string containerSid)
    {
        nint directory = Open(DirectoryPath + @"\" + containerSid, out int status);
        if (status == 0)
        {
            _ = NtClose(directory);
            return true;
        }

        // A refusal of access names a directory that is there.
        return status switch
        {
            StatusNameNotFound or StatusPathNotFound => false,
            StatusAccessDenied => true,
            _ => null,
        };
    }

    /// <summary>
    /// How full the table is, and how many of its entries are those of <paramref name="ownProfiles"/>, the profile names this
    /// product has used; null when the table cannot be read.
    /// </summary>
    public static SandboxTableReading? Read(IEnumerable<string> ownProfiles)
    {
        ArgumentNullException.ThrowIfNull(ownProfiles);
        IReadOnlySet<string>? entries = Entries();
        if (entries is null)
        {
            return null;
        }

        int own = ownProfiles.Distinct(StringComparer.Ordinal).Count(name => entries.Contains(AppContainerProfile.SidOf(name)));
        return new SandboxTableReading(entries.Count, own);
    }

    private static nint Open(string path, out int status)
    {
        nint handle = 0;
        fixed (char* text = path)
        {
            var name = new UnicodeString { Length = (ushort)(path.Length * sizeof(char)), MaximumLength = (ushort)(path.Length * sizeof(char)), Buffer = text };
            var attributes = new ObjectAttributes { Length = (uint)sizeof(ObjectAttributes), ObjectName = &name, Attributes = CaseInsensitive };
            status = NtOpenDirectoryObject(&handle, DirectoryQuery, &attributes);
        }

        return handle;
    }

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtOpenDirectoryObject(nint* handle, uint access, ObjectAttributes* attributes);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtQueryDirectoryObject(nint handle, void* buffer, uint length, byte returnSingleEntry, byte restartScan, uint* context, uint* returned);

    [LibraryImport("ntdll.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int NtClose(nint handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        public ushort Length;
        public ushort MaximumLength;
        public char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public uint Length;
        public nint RootDirectory;
        public UnicodeString* ObjectName;
        public uint Attributes;
        public void* SecurityDescriptor;
        public void* SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DirectoryEntry
    {
        public UnicodeString Name;
        public UnicodeString TypeName;
    }
}
