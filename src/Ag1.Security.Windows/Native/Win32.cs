using System.Globalization;
using System.Runtime.InteropServices;
using Ag1.Domain.Errors;

namespace Ag1.Security.Windows.Native;

/// <summary>Turns a failed Windows call into the product's own error, naming the function and the system error.</summary>
internal static class Win32
{
    /// <summary>The error of the call that just failed on this thread.</summary>
    public static ContainmentException Failure(ErrorCode code, string function) =>
        Failure(code, function, Marshal.GetLastPInvokeError());

    public static ContainmentException Failure(ErrorCode code, string function, int error) =>
        new(code, string.Create(CultureInfo.InvariantCulture, $"{function} failed with error {error} (0x{error:X8})."));
}
