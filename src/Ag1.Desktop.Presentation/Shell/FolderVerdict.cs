namespace Ag1.Desktop.Presentation.Shell;

/// <summary>What the composer's folder chooser makes of a folder before it is chosen (plan revision 150).</summary>
public enum FolderVerdict
{
    /// <summary>Nothing to say: it can be chosen.</summary>
    Fine = 0,

    /// <summary>It holds a great deal of the user's own files: the chooser says what that hands over and asks once more.</summary>
    Wide,

    /// <summary>The Host refuses it as a workspace, as the Workspaces page's grant does: the chooser says why and stops.</summary>
    Refused,
}
