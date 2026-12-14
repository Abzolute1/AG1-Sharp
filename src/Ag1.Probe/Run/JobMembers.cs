using System.Buffers.Binary;
using Windows.Win32;
using Windows.Win32.System.JobObjects;

namespace Ag1.Probe.Run;

/// <summary>The processes that share a job with the calling process, asked of the job itself.</summary>
internal static class JobMembers
{
    // JOBOBJECT_BASIC_PROCESS_ID_LIST on x64, the only architecture the product is built for: two 32-bit
    // counts, then one 64-bit id per process.
    private const int CountOffset = sizeof(uint);
    private const int IdsOffset = 2 * sizeof(uint);
    private const int IdSize = sizeof(ulong);
    private const int MostProcesses = 1_024;

    /// <summary>
    /// The ids of every process in the job the calling process is in; empty when it is in no job. A null job
    /// handle makes the system answer for the caller's own job, so no handle and no access right is needed.
    /// </summary>
    public static IReadOnlyList<int> OfOwnJob()
    {
        byte[] buffer = new byte[IdsOffset + (MostProcesses * IdSize)];
        if (!PInvoke.QueryInformationJobObject(null, JOBOBJECTINFOCLASS.JobObjectBasicProcessIdList, buffer))
        {
            return [];
        }

        int count = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(CountOffset)), MostProcesses);
        int[] ids = new int[count];
        for (int index = 0; index < count; index++)
        {
            ids[index] = (int)BinaryPrimitives.ReadUInt64LittleEndian(buffer.AsSpan(IdsOffset + (index * IdSize)));
        }

        return ids;
    }
}
