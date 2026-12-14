namespace Ag1.Domain.Tools;

/// <summary>How thoroughly a workspace revision is computed (design spec §7.5 <c>workspace.revision</c>).</summary>
public enum WorkspaceRevisionMode
{
    /// <summary>Never a mode; the value of an unset field.</summary>
    None = 0,

    /// <summary>From each file's path, size and last write time.</summary>
    Stat,

    /// <summary>From each file's path and content.</summary>
    Content,
}
