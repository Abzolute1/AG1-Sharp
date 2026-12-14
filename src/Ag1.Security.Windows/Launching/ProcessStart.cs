using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Security.Windows.Launching;

/// <summary>Everything the operating system needs to create one contained process.</summary>
/// <param name="ApplicationPath">The pinned executable's final path.</param>
/// <param name="CommandLine">The quoted command line.</param>
/// <param name="EnvironmentBlock">The constructed environment block.</param>
/// <param name="CurrentDirectory">The session scratch directory.</param>
/// <param name="Job">The job the process is created in.</param>
/// <param name="StandardInput">The child's end of the input pipe.</param>
/// <param name="StandardOutput">The child's end of the output pipe.</param>
/// <param name="StandardError">The child's end of the error pipe.</param>
/// <param name="ContainerSid">The AppContainer SID, or null for the host-control tier, which runs under a restricted user token.</param>
/// <param name="CapabilitySids">The capability SIDs of the token; empty for the host-control tier.</param>
internal sealed record ProcessStart(
    string ApplicationPath,
    string CommandLine,
    string EnvironmentBlock,
    string CurrentDirectory,
    SafeFileHandle Job,
    SafeHandle StandardInput,
    SafeHandle StandardOutput,
    SafeHandle StandardError,
    string? ContainerSid,
    IReadOnlyList<string> CapabilitySids);
