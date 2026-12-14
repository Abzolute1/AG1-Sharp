using System.Runtime.InteropServices;
using Ag1.Security.Windows.Native;
using Windows.Win32.Security;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The <c>SECURITY_CAPABILITIES</c> of an AppContainer token in native memory: the container SID and the array of
/// capability SIDs it points to, all kept alive until this object is disposed.
/// </summary>
internal sealed unsafe class NativeCapabilities : IDisposable
{
    private const uint Enabled = 0x4;

    private readonly SafeSid _container;
    private readonly SafeSid[] _capabilities;
    private SID_AND_ATTRIBUTES* _array;

    public NativeCapabilities(string containerSid, IReadOnlyList<string> capabilitySids)
    {
        _container = SafeSid.Parse(containerSid);
        _capabilities = new SafeSid[capabilitySids.Count];
        _array = (SID_AND_ATTRIBUTES*)NativeMemory.AllocZeroed((nuint)Math.Max(capabilitySids.Count, 1), (nuint)sizeof(SID_AND_ATTRIBUTES));
        try
        {
            for (int index = 0; index < capabilitySids.Count; index++)
            {
                _capabilities[index] = SafeSid.Parse(capabilitySids[index]);
                _array[index] = new SID_AND_ATTRIBUTES { Sid = _capabilities[index].Sid, Attributes = Enabled };
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>The structure to hand to the attribute list. Its pointers are valid while this object is alive.</summary>
    public SECURITY_CAPABILITIES Value => new()
    {
        AppContainerSid = _container.Sid,
        Capabilities = _array,
        CapabilityCount = (uint)_capabilities.Length,
    };

    /// <inheritdoc />
    public void Dispose()
    {
        if (_array is not null)
        {
            NativeMemory.Free(_array);
            _array = null;
        }

        foreach (SafeSid? capability in _capabilities)
        {
            capability?.Dispose();
        }

        _container.Dispose();
    }
}
