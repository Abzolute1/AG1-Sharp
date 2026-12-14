namespace Ag1.Desktop.Presentation.Shell;

/// <summary>Whose local model server runs, as far as the desktop can tell.</summary>
public enum LocalServerState
{
    /// <summary>No server AG1 started runs, and none was found answering.</summary>
    None,

    /// <summary>A server AG1 started runs: in this run, or in an earlier one that kept it.</summary>
    Started,

    /// <summary>A server answers that AG1 did not start: the owner's own, say, started in a terminal. AG1 never stops it.</summary>
    Outside,
}
