namespace Ag1.Domain.Primitives;

/// <summary>The families of journal stream.</summary>
public enum StreamKind
{
    /// <summary>The single <c>journal</c> stream: epoch and recovery events.</summary>
    Journal = 0,

    /// <summary>A <c>session/&lt;sessionId&gt;</c> stream: everything that happens in one session.</summary>
    Session,

    /// <summary>A <c>workspace/&lt;workspaceId&gt;</c> stream: grants and contained launches (journal schema 2).</summary>
    Workspace,

    /// <summary>The single <c>policy</c> stream: the mode and the user's rules (journal schema 3).</summary>
    Policy,
}
