namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// One result of the command palette (v11, stage C): a session to open or a command to run. The palette shows the title, a muted
/// detail and, at the right, a command's keys or a session's state.
/// </summary>
/// <param name="Id">For a command its id; for a session <c>session:</c> and its id.</param>
/// <param name="Title">What it is called.</param>
/// <param name="Detail">A muted word or two: a session's workspace, or what a command concerns.</param>
/// <param name="Trailing">At the right: a command's keys, or what a session waits for.</param>
/// <param name="Keywords">Other words it is found by, such as <c>theme</c> for the themes.</param>
/// <param name="SessionId">The session it opens; null for a command.</param>
public sealed record PaletteEntry(string Id, string Title, string Detail, string Trailing, string Keywords = "", string? SessionId = null)
{
    /// <summary>Whether it opens a session.</summary>
    public bool IsSession => SessionId is not null;

    /// <summary>The automation id of its row.</summary>
    public string AutomationId => "palette.item." + (SessionId ?? Id);

    /// <summary>What a screen reader says for its row.</summary>
    public string AccessibleName => string.Join(", ", new[] { Title, Detail, Trailing }.Where(static part => part.Length > 0));

    /// <summary>A session's entry: its name, its workspace, and what it waits for or that it runs.</summary>
    public static PaletteEntry Of(SessionItem session)
    {
        ArgumentNullException.ThrowIfNull(session);
        string state = session switch
        {
            { Run: "reviewRequired" } => "Review",
            { Run: "needsApproval" } => "Approval",
            { IsRunning: true } => "Running",
            { IsClosed: true } => "Closed",
            _ => string.Empty,
        };
        return new PaletteEntry("session:" + session.SessionId, session.Name, session.WorkspaceName, state, "session", session.SessionId);
    }
}
