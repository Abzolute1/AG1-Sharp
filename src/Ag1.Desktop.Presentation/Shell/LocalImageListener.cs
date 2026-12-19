using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// Owns just the verified server launched for this window. It is never adopted by a later window.
/// File verification, process lifetime and the loopback listener must all refer to this one launch.
/// </summary>
public sealed partial class LocalImageListener : IImageServerProcess
{
    private readonly LocalServerJob _job;
    private readonly QwenImageBundle _bundle;
    private readonly SafeProcessHandle _child;
    private readonly uint _id;
    private bool _disposed;

    private LocalImageListener(LocalServerJob job, QwenImageBundle bundle, SafeProcessHandle child, uint id, int port) =>
        (_job, _bundle, _child, _id, Port) = (job, bundle, child, id, port);

    /// <summary>Takes ownership on success only, while the child is still suspended.</summary>
    public static LocalImageListener Take(QwenImageBundle bundle, SafeProcessHandle child, int port)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(child);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1024);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        uint id = LocalServerJob.IdOf(child);
        if (id == 0 || !string.Equals(LocalServerJob.ImageOf(child), bundle.Executable, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The image server doesn’t match this installation.");
        }

        LocalServerJob? job = null;
        try
        {
            job = LocalServerJob.Create(keep: false) ?? throw new InvalidOperationException("Windows could not track the image server.");
            if (!job.Add(child))
            {
                throw new InvalidOperationException("Windows could not attach the image server to AG1.");
            }

            var listener = new LocalImageListener(job, bundle, child, id, port);
            job = null;
            return listener;
        }
        finally
        {
            job?.Dispose();
        }
    }

    /// <inheritdoc />
    public int Port { get; }

    /// <summary>True until the original process handle is signaled or the window stops the server.</summary>
    public bool Running => !_disposed && LocalServerJob.Runs(_child);

    /// <inheritdoc />
    public bool Listening => Running && OwnsListener(_id, Port) && Running;

    internal static unsafe bool OwnsListener(uint process, int port)
    {
        const uint Ipv4 = 2, ListenersWithPid = 3, MoreSpace = 122;
        uint size = 0;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (size > 4 * 1024 * 1024)
            {
                return false;
            }

            byte[] table = new byte[size];
            fixed (byte* data = table)
            {
                uint status = GetExtendedTcpTable(data, ref size, 0, Ipv4, ListenersWithPid, 0);
                if (status != MoreSpace)
                {
                    return status == 0 && size <= table.Length && Contains(table.AsSpan(0, (int)size), process, port);
                }
            }
        }

        return false;
    }

    internal static bool Contains(ReadOnlySpan<byte> table, uint process, int port)
    {
        // MIB_TCPTABLE_OWNER_PID: count followed by 24-byte IPv4 rows. Only the port uses network byte order here.
        const int Row = 24;
        if (table.Length < sizeof(uint) || process == 0 || port is < 1024 or > 65535)
        {
            return false;
        }

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(table);
        table = table[sizeof(uint)..];
        if (count > table.Length / Row)
        {
            return false;
        }

        for (int i = 0; i < count; i++, table = table[Row..])
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(table) == 2
                && BinaryPrimitives.ReadUInt32LittleEndian(table[4..]) == 0x0100007f
                && BinaryPrimitives.ReadUInt16BigEndian(table[8..]) == port
                && BinaryPrimitives.ReadUInt32LittleEndian(table[20..]) == process)
            {
                return true;
            }
        }

        return false;
    }

    [LibraryImport("iphlpapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial uint GetExtendedTcpTable(byte* table, ref uint size, int sort, uint family, uint kind, uint reserved);

    /// <summary>Closing the job ends only this process tree. A desktop crash closes the same handle.</summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _job.Dispose();
            _child.Dispose();
            _bundle.Dispose();
        }
    }
}
