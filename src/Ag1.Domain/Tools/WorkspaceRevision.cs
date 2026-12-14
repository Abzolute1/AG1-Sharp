using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tools;

/// <summary>A digest over the files of a workspace: two equal revisions mean nothing the mode looks at differs.</summary>
/// <param name="Revision">The digest.</param>
/// <param name="FileCount">How many files it covers.</param>
/// <param name="Bytes">Their total size.</param>
public sealed record WorkspaceRevision(Sha256Digest Revision, long FileCount, long Bytes);
