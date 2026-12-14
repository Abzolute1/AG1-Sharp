using System.Text.RegularExpressions;
using Ag1.Testing;

namespace Ag1.Desktop.Tests.Architecture;

/// <summary>
/// The desktop hands a process it starts no handle but the ones it names (audit 2026-12-02, P15). The desktop's executable is a WinUI
/// app that no test assembly references, so its launches are read from its source: every <c>CreateProcess</c> that lets handles be
/// inherited does so in a file that names them in a <c>PROC_THREAD_ATTRIBUTE_HANDLE_LIST</c> and passes the extended start-up
/// information. Starting the local model server for real is the owner's (it needs llama-server and a model).
/// </summary>
public sealed partial class ProcessLaunchTests
{
    [Fact]
    public void Every_launch_that_inherits_handles_names_them_in_a_handle_list()
    {
        string[] inheriting = [.. Directory.EnumerateFiles(RepositoryPaths.Source("Ag1.Desktop"), "*.cs", SearchOption.AllDirectories)
            .Where(static file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(static file => InheritingLaunch().IsMatch(File.ReadAllText(file)))];

        Assert.Contains(inheriting, static file => file.EndsWith("LocalModelServer.cs", StringComparison.Ordinal));
        Assert.All(inheriting, static file =>
        {
            string source = File.ReadAllText(file);
            Assert.Contains("PInvoke.PROC_THREAD_ATTRIBUTE_HANDLE_LIST", source, StringComparison.Ordinal);
            Assert.Contains("PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT", source, StringComparison.Ordinal);
            Assert.DoesNotContain("bInheritHandles: true", source, StringComparison.Ordinal);
        });
    }

    /// <summary>A call of <c>CreateProcess</c> whose fifth argument lets handles be inherited.</summary>
    [GeneratedRegex(@"CreateProcess\((?:[^,()]+|\([^()]*\)),(?:[^,()]+|\([^()]*\)),[^,]+,[^,]+,\s*(?:bInheritHandles:\s*)?true\s*,", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1_000)]
    private static partial Regex InheritingLaunch();
}
