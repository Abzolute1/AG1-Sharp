using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ag1.Host.LocalModels.Backends;

/// <summary>
/// What a backend folder holds, read from its files without running anything: its version from the marker the Host writes when it
/// unpacks one, else from a <c>bNNNNN</c> build number in the folder's name; its build from the ggml libraries beside the server
/// (<c>ggml-cuda.dll</c> with <c>cudart64_12.dll</c> is CUDA 12, <c>ggml-vulkan.dll</c> is Vulkan, and so on).
/// </summary>
internal static partial class BackendFolders
{
    /// <summary>The server a backend starts.</summary>
    public const string ServerName = "llama-server.exe";

    /// <summary>The marker the Host writes into a folder it unpacked.</summary>
    public const string MarkerName = "ag1s-backend.json";

    /// <summary>The version and build of the backend in <paramref name="folder"/>, each null when the folder does not say.</summary>
    public static (string? Version, string? Flavour) Read(string folder)
    {
        string marker = Path.Combine(folder, MarkerName);
        if (File.Exists(marker))
        {
            try
            {
                if (JsonSerializer.Deserialize(File.ReadAllBytes(marker), LocalJsonContext.Default.BackendMarker) is { Version: 1 } read)
                {
                    return (read.Tag, read.Flavour);
                }
            }
            catch (Exception unreadable) when (unreadable is JsonException or IOException or UnauthorizedAccessException)
            {
                // Read from the files instead.
            }
        }

        Match build = Build().Match(Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)));
        return (build.Success ? build.Value.ToLowerInvariant() : null, Flavour(folder));
    }

    /// <summary>The build of the server in <paramref name="folder"/>, from the libraries beside it; null when there is none.</summary>
    public static string? Flavour(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return null;
        }

        bool Has(string pattern) => Directory.EnumerateFiles(folder, pattern).Any();
        if (Has("ggml-cuda*.dll"))
        {
            return Has("cudart64_13*.dll") ? "CUDA 13" : Has("cudart64_12*.dll") ? "CUDA 12" : "CUDA";
        }

        return Has("ggml-vulkan*.dll") ? "Vulkan"
            : Has("ggml-hip*.dll") ? "ROCm"
            : Has("ggml-sycl*.dll") ? "SYCL"
            : Has("ggml-openvino*.dll") ? "OpenVINO"
            : Has("ggml-opencl*.dll") ? "OpenCL"
            : File.Exists(Path.Combine(folder, ServerName)) ? "CPU" : null;
    }

    /// <summary>A llama.cpp build number, such as <c>b12606</c>, standing on its own in a name.</summary>
    [GeneratedRegex(@"(?<![A-Za-z0-9])b\d{3,6}(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex Build();
}
