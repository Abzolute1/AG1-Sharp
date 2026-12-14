namespace Ag1.Desktop.Presentation.Shell;

/// <summary>
/// Whether a folder is too broad to hand to a model (plan revision 150), judged before the composer's folder chooser asks the Host for it,
/// with one sentence of what choosing it would hand over. A drive, the profile folder or a folder holding it, Windows, Program Files,
/// ProgramData and AG1 Sharp's own folders are refused, as the Host refuses granting them from the Workspaces page; the profile's own
/// large folders are allowed after asking once more. Every form of the folder is judged: as named and its final form, so a different
/// case, a trailing separator, a short (8.3) name or a junction lands on the same verdict.
/// </summary>
public static class BroadFolders
{
    /// <summary>The verdict on <paramref name="path"/> against <paramref name="places"/>, and its sentence; empty words when it is fine.</summary>
    public static (FolderVerdict Verdict, string Words) Judge(string path, BroadPlaces places)
    {
        ArgumentNullException.ThrowIfNull(places);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path.Trim()))
        {
            return (FolderVerdict.Refused, "Choose a folder by its full path, such as C:\\Projects\\game.");
        }

        IReadOnlyList<string> forms = FolderPaths.Forms(path.Trim());
        string shown = forms[0];
        if (path.Trim().StartsWith(@"\\", StringComparison.Ordinal))
        {
            return (FolderVerdict.Refused, shown + " is on another computer, and only a folder on this PC can be a workspace.");
        }

        if (forms.Any(FolderPaths.IsDriveRoot))
        {
            return (FolderVerdict.Refused, shown + " is a whole drive: a model working there could read and change everything on it, so it cannot be a workspace; choose a folder inside it.");
        }

        if (forms.Any(form => places.Profile.Any(profile => FolderPaths.IsOrIsInside(profile, form))))
        {
            return (FolderVerdict.Refused, shown + " holds your whole user folder, with your settings and saved sign-ins, so it cannot be a workspace; choose a folder inside it.");
        }

        if (forms.Any(form => places.System.Any(system => FolderPaths.Overlaps(form, system))))
        {
            return (FolderVerdict.Refused, shown + " belongs to Windows or its installed programs: a model working there could change how this PC runs, so it cannot be a workspace.");
        }

        if (forms.Any(form => places.Own.Any(own => FolderPaths.Overlaps(form, own))))
        {
            return (FolderVerdict.Refused, shown + " holds AG1 Sharp's own files, its record of your sessions among them, which a model must never change, so it cannot be a workspace.");
        }

        return forms.Any(form => places.Wide.Any(wide => FolderPaths.Same(form, wide)))
            ? (FolderVerdict.Wide, "Everything in " + shown + " would be open to the model, to read and to change; work there anyway?")
            : (FolderVerdict.Fine, string.Empty);
    }
}
