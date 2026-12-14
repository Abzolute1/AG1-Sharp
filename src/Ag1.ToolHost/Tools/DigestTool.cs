using System.Security.Cryptography;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.ToolHost.Execution;
using Ag1.Tools;
using Ag1.Tools.Arguments;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tools;

/// <summary>
/// <c>digest</c> (plan revision 36, design notes K4): the current SHA-256 of each named
/// workspace file, so that the Host can check a task state's <c>file:</c> references without reading the workspace
/// itself. Internal: not in the model's catalog, reached only through the dry run of a <c>task_state</c> call. Each
/// file is opened through the workspace handle, as <c>read</c> opens one (PA-2 to PA-6), and hashed whole, at any size.
/// </summary>
internal sealed class DigestTool : ITool
{
    /// <summary>The most files one call hashes (plan revision 38: the freshness check of 16 memory entries of 8 sources).</summary>
    public const int MaxPaths = 128;

    private const int BufferBytes = 64 * 1024;

    public string Name => ToolNames.Digest;

    public async ValueTask<ToolOutcome> RunAsync(ToolContext context, ReadOnlyMemory<byte> arguments, CancellationToken cancellationToken)
    {
        DigestArguments call = ToolJson.ReadArguments<DigestArguments>(arguments.Span);
        if (call.Paths.Count is 0 or > MaxPaths)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"digest hashes 1 to {MaxPaths} files.");
        }

        var files = new List<DigestedFile>(call.Paths.Count);
        foreach (string path in call.Paths)
        {
            files.Add(new DigestedFile(path, await HashAsync(context, path, cancellationToken).ConfigureAwait(false)));
        }

        return ToolOutcome.Read(new DigestData(files));
    }

    private static async Task<string?> HashAsync(ToolContext context, string path, CancellationToken cancellationToken)
    {
        FileStream file;
        try
        {
            file = context.Workspace.OpenRead(path);
        }
        catch (WorkspacePathException absent) when (absent.Code == ErrorCodes.PathNotFound)
        {
            return null;
        }

        await using (file.ConfigureAwait(false))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[BufferBytes];
            int read;
            while ((read = await file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                hash.AppendData(buffer, 0, read);
            }

            return ExpectedDigest.Hex(new Sha256Digest(hash.GetHashAndReset()));
        }
    }
}
