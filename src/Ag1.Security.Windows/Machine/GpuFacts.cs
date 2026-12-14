namespace Ag1.Security.Windows.Machine;

/// <summary>One graphics adapter as DXGI describes it.</summary>
/// <param name="Name">Its name, such as <c>NVIDIA GeForce RTX 4080</c>.</param>
/// <param name="VendorId">Its PCI vendor: 0x10DE NVIDIA, 0x1002 AMD, 0x8086 Intel.</param>
/// <param name="DedicatedBytes">Its own memory (<c>DedicatedVideoMemory</c>); an integrated adapter has little or none.</param>
/// <param name="SharedBytes">The system memory it may borrow (<c>SharedSystemMemory</c>).</param>
/// <param name="DriverVersion">Its driver's version as Windows numbers it (<c>32.0.16.1692</c>); null when it could not be read.</param>
public sealed record GpuFacts(string Name, uint VendorId, long DedicatedBytes, long SharedBytes, string? DriverVersion)
{
    /// <summary>NVIDIA's PCI vendor id.</summary>
    public const uint Nvidia = 0x10DE;

    /// <summary>AMD's PCI vendor id.</summary>
    public const uint Amd = 0x1002;

    /// <summary>Intel's PCI vendor id.</summary>
    public const uint Intel = 0x8086;

    /// <summary>
    /// The driver's version as NVIDIA names it, such as <c>616.92</c> for Windows' <c>32.0.16.1692</c>: the last digit of the third
    /// part and the fourth part, read as five digits; null for another vendor or a version that does not have that form.
    /// </summary>
    public string? NvidiaDriver
    {
        get
        {
            if (VendorId != Nvidia || DriverVersion?.Split('.') is not [_, _, { Length: > 0 } third, { Length: 4 } fourth])
            {
                return null;
            }

            string digits = third[^1..] + fourth;
            return digits.All(char.IsAsciiDigit) ? digits[..3] + "." + digits[3..] : null;
        }
    }
}
