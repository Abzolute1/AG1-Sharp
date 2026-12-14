using Ag1.Domain.Errors;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Paths;
using Ag1.ToolHost.Tools;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Revision;

/// <summary>
/// The manifest of the files that match given globs (P4.4 contract 9's baseline; plan revision 39, V5): every file not
/// ignored that matches any of them, sorted as the content revision sorts, each read whole and hashed, under the same
/// limits and refusals.
/// </summary>
internal static class ManifestCalculator
{
    public static Task<WorkspaceManifest> ComputeAsync(WorkspaceHandle workspace, IReadOnlyList<string> globs, CancellationToken cancellationToken, RevisionCalculator.ReadProgress? progress = null) =>
        ComputeAsync(workspace, globs, SourceLimits.Contract, cancellationToken, progress);

    /// <summary>The manifest under <paramref name="limits"/>; <paramref name="progress"/> is told after each file read, as a revision's is.</summary>
    public static async Task<WorkspaceManifest> ComputeAsync(WorkspaceHandle workspace, IReadOnlyList<string> globs, SourceLimits limits, CancellationToken cancellationToken, RevisionCalculator.ReadProgress? progress = null)
    {
        PathGlob[] parsed = Parse(globs);
        IgnoreRules rules = await IgnoreRules.ReadAsync(workspace, cancellationToken).ConfigureAwait(false);
        var files = new List<ManifestEntry>();
        long bytes = 0;
        foreach (WalkedSource file in SourceWalk.Files(workspace, rules, limits, content: true, cancellationToken).Where(file => parsed.Any(glob => glob.Matches(file.Path))))
        {
            files.Add(new ManifestEntry(file.Path, ExpectedDigest.Hex(await RevisionCalculator.DigestAsync(workspace, file.Path, cancellationToken).ConfigureAwait(false))));
            bytes += file.Entry.Length;
            if (progress is not null)
            {
                await progress(files.Count, bytes).ConfigureAwait(false);
            }
        }

        return new WorkspaceManifest(files, bytes);
    }

    private static PathGlob[] Parse(IReadOnlyList<string> globs)
    {
        if (globs.Count is 0 or > PathGlob.MaxGlobs)
        {
            throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"A manifest takes 1 to {PathGlob.MaxGlobs} globs.");
        }

        var parsed = new PathGlob[globs.Count];
        for (int index = 0; index < globs.Count; index++)
        {
            parsed[index] = PathGlob.TryParse(globs[index], out PathGlob? glob, out string? problem)
                ? glob!
                : throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"The glob '{globs[index]}' is refused: {problem}.");
        }

        return parsed;
    }
}
