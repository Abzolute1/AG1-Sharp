using System.Runtime.InteropServices;
using Ag1.Domain.Errors;
using Ag1.Security.Windows.Native;
using Windows.Win32;
using Windows.Win32.System.Threading;

namespace Ag1.Security.Windows.Launching;

/// <summary>
/// The attribute list of an extended process creation. The operating system keeps pointers to the attribute
/// values, so each value is copied into memory this object owns and frees only after the list itself.
/// </summary>
internal sealed unsafe class ProcThreadAttributes : IDisposable
{
    private readonly List<nint> _values = [];
    private void* _list;

    public ProcThreadAttributes(uint count)
    {
        nuint size = 0;

        // The first call is made only to learn the size and is expected to fail.
        PInvoke.InitializeProcThreadAttributeList(default, count, ref size);
        _list = NativeMemory.AllocZeroed(size);
        if (!PInvoke.InitializeProcThreadAttributeList(new LPPROC_THREAD_ATTRIBUTE_LIST(_list), count, ref size))
        {
            ContainmentException failure = Win32.Failure(ErrorCodes.ContainmentSetupFailed, "InitializeProcThreadAttributeList");
            NativeMemory.Free(_list);
            _list = null;
            throw failure;
        }
    }

    /// <summary>The list, for <c>STARTUPINFOEX</c>.</summary>
    public LPPROC_THREAD_ATTRIBUTE_LIST List => new(_list);

    /// <summary>Adds an attribute with a copy of <paramref name="value"/>.</summary>
    public void Add<T>(nuint attribute, ReadOnlySpan<T> value)
        where T : unmanaged
    {
        nuint bytes = (nuint)(value.Length * sizeof(T));
        void* copy = NativeMemory.Alloc(bytes);
        _values.Add((nint)copy);
        value.CopyTo(new Span<T>(copy, value.Length));
        if (!PInvoke.UpdateProcThreadAttribute(List, 0, attribute, copy, bytes, null, null))
        {
            throw Win32.Failure(ErrorCodes.ContainmentSetupFailed, "UpdateProcThreadAttribute");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_list is not null)
        {
            PInvoke.DeleteProcThreadAttributeList(List);
            NativeMemory.Free(_list);
            _list = null;
        }

        foreach (nint value in _values)
        {
            NativeMemory.Free((void*)value);
        }

        _values.Clear();
    }
}
