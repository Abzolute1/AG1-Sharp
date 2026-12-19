namespace Ag1.ToolHost.Tools;

/// <summary>
/// Keeps Node's child processes from hanging in a container (2026-12-10). libuv before 1.53.0 names the pipe it gives a child
/// <c>\\?\pipe\uv\&lt;n&gt;-&lt;pid&gt;</c>; inside an AppContainer Windows refuses every name outside <c>\\.\pipe\LOCAL\</c> with
/// <c>ERROR_ACCESS_DENIED</c>, which libuv's <c>uv__pipe_server</c> takes for a name collision and retries forever, at full CPU and
/// before the child exists (libuv 1.51.0 and 1.52.1, src/win/pipe.c; fixed by libuv 2cadaa4 in 1.53.0; measured in containers
/// with Node 22.17.0 and 26.14.0). A contained tool host therefore writes <c>NodeSandbox.cjs</c> into its own temporary folder and
/// adds it to <c>NODE_OPTIONS</c>, which every command it starts inherits: for a Node that cannot start a piped child there, every
/// form of child process gives the child files in place of pipes for its standard streams, and what files cannot stand in for (an
/// IPC channel, a pipe beyond fd 2, input written to a running child) fails at once with <see cref="Marker"/>, and is recorded in
/// the command's own <see cref="NodeRefusals"/> file. A Node with a fixed libuv is left alone. Nothing of this happens outside a
/// container: a command run with the user's full rights has a tool host of its own, which is not contained.
/// </summary>
internal static class NodeSandbox
{
    /// <summary>What the error of a refused child carries, which <see cref="SandboxHints"/> recognises.</summary>
    public const string Marker = "ag1s-sandbox-pipe";

    /// <summary>The variable naming the file a command's Node processes record each refusal in (<see cref="NodeRefusals"/>).</summary>
    public const string RefusalsVariable = "AG1S_NODE_REFUSALS";

    /// <summary>The variable Node reads its options from, which the launcher sets for every container.</summary>
    public const string OptionsVariable = "NODE_OPTIONS";

    private const string FileName = "ag1s-node-sandbox.cjs";
    private const string Resource = "Ag1.ToolHost.NodeSandbox.cjs";

    /// <summary>
    /// Writes the script into <paramref name="folder"/> and returns <c>NODE_OPTIONS</c> with it required after
    /// <paramref name="options"/>; <paramref name="options"/> unchanged when the script could not be written.
    /// </summary>
    public static string? Install(string folder, string? options)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            using Stream? source = typeof(NodeSandbox).Assembly.GetManifestResourceStream(Resource);
            if (source is null)
            {
                return options;
            }

            // Publish a complete preload in one rename. A failed or concurrent setup must
            // neither truncate a running command's script nor publish a partial script.
            string pending = Path.Combine(folder, Path.GetRandomFileName());
            var target = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (target)
                {
                    source.CopyTo(target);
                }

                File.Move(pending, path, overwrite: true);
            }
            catch
            {
                File.Delete(pending);
                throw;
            }
        }
        catch (Exception unwritten) when (unwritten is IOException or UnauthorizedAccessException)
        {
            return options;
        }

        return Options(options, path);
    }

    /// <summary>
    /// <paramref name="options"/> with <paramref name="script"/> required after it. The path is quoted, for a data folder whose path
    /// has a space, and written with forward slashes, since Node reads a backslash inside quotes as an escape.
    /// </summary>
    public static string Options(string? options, string script)
    {
        string required = "--require \"" + script.Replace('\\', '/') + "\"";
        return string.IsNullOrWhiteSpace(options) ? required : options.TrimEnd() + " " + required;
    }

    /// <summary>Adds the script to this process's <c>NODE_OPTIONS</c>, which every command it starts inherits.</summary>
    public static void InstallForCommands() =>
        Environment.SetEnvironmentVariable(OptionsVariable, Install(Path.GetTempPath(), Environment.GetEnvironmentVariable(OptionsVariable)));
}
