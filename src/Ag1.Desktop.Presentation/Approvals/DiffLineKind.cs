namespace Ag1.Desktop.Presentation.Approvals;

/// <summary>What a line of a unified diff is.</summary>
public enum DiffLineKind
{
    /// <summary>A line both sides have.</summary>
    Context = 0,

    /// <summary>A line the change adds.</summary>
    Added,

    /// <summary>A line the change removes.</summary>
    Removed,

    /// <summary>The <c>---</c> and <c>+++</c> lines naming the file.</summary>
    Header,

    /// <summary>A hunk's <c>@@</c> line.</summary>
    Hunk,

    /// <summary>A note such as <c>\ No newline at end of file</c>.</summary>
    Note,
}
