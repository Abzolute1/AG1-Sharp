using System.Diagnostics;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The composer's folder chooser before it asks the Host (plan revision 150): a project's name and folder are checked with one plain
/// sentence each and nothing is overwritten; a drive, the profile folder, Windows and the programs' folders and AG1 Sharp's own folders
/// are refused whatever their case, trailing separator, short (8.3) name or junction; the profile's large folders are asked about once
/// more. Every folder is one this test makes in its own temporary folder and removes; the places it judges against stand for the real ones.
/// </summary>
public sealed class FolderSafetyTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("ag1s-folders-").FullName;
    private readonly BroadPlaces _places;

    public FolderSafetyTests()
    {
        foreach (string folder in (string[])[Profile, Documents, Windows, Programs, Data])
        {
            _ = Directory.CreateDirectory(folder);
        }

        _places = new BroadPlaces(FolderPaths.Forms(Profile), [.. FolderPaths.Forms(Windows), .. FolderPaths.Forms(Programs)], FolderPaths.Forms(Data), FolderPaths.Forms(Documents));
    }

    private string Profile => Path.Combine(_root, "Users", "me");

    private string Documents => Path.Combine(Profile, "Documents");

    private string Windows => Path.Combine(_root, "Windows");

    private string Programs => Path.Combine(_root, "Program Files Long Name");

    private string Data => Path.Combine(_root, "Local", "AG1Sharp");

    public void Dispose()
    {
        // Junctions first, so that removing the tree never walks into what they lead to.
        foreach (string link in Directory.EnumerateDirectories(_root, "*", SearchOption.TopDirectoryOnly).Where(static folder => new DirectoryInfo(folder).LinkTarget is not null))
        {
            Directory.Delete(link);
        }

        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void A_project_name_that_cannot_be_a_folder_gets_one_plain_sentence_each()
    {
        Assert.Null(ProjectFolders.NameProblem("my-game"));
        Assert.Null(ProjectFolders.NameProblem("  Space shooter 2  "));
        Assert.Equal("Give the project a name.", ProjectFolders.NameProblem("   "));
        Assert.Equal("A folder name cannot hold < > : \" / \\ | ? or *.", ProjectFolders.NameProblem("game: the sequel"));
        Assert.Equal("A folder name cannot hold < > : \" / \\ | ? or *.", ProjectFolders.NameProblem(@"games\new"));
        Assert.Equal("A folder name cannot hold < > : \" / \\ | ? or *.", ProjectFolders.NameProblem("tab\there"));
        Assert.Equal("A folder name cannot end with a dot.", ProjectFolders.NameProblem("draft."));
        Assert.Equal("Windows keeps the name CON for itself; choose another.", ProjectFolders.NameProblem("con"));
        Assert.Equal("Windows keeps the name LPT1 for itself; choose another.", ProjectFolders.NameProblem("lpt1.txt"));
        Assert.Equal("That name is too long; keep it under 100 characters.", ProjectFolders.NameProblem(new string('a', 101)));
        Assert.Equal(Path.Combine(Documents, "my-game"), ProjectFolders.Target(Documents + @"\", "  my-game "));
        Assert.EndsWith(@"\Documents\AG1 Projects", ProjectFolders.Parent("  "), StringComparison.Ordinal);
        Assert.Equal(Documents, ProjectFolders.Parent(Documents));
    }

    [Fact]
    public void A_project_folder_is_made_or_used_empty_and_one_with_files_a_file_or_an_unmakeable_path_is_refused_without_a_change()
    {
        string parent = Path.Combine(_root, "AG1 Projects");
        string fresh = ProjectFolders.Target(parent, "fresh");
        Assert.Null(ProjectFolders.TargetProblem(fresh));
        Assert.Null(ProjectFolders.Make(fresh));
        Assert.True(Directory.Exists(fresh));

        // An empty folder already there is used as it is; one with a file in it is left alone.
        Assert.Null(ProjectFolders.Make(fresh));
        string kept = Path.Combine(fresh, "notes.txt");
        File.WriteAllText(kept, "mine");
        Assert.Equal("A folder named fresh is already there with files in it; choose another name, or use it with Use a folder on this PC.", ProjectFolders.Make(fresh));
        Assert.Equal("mine", File.ReadAllText(kept));

        string file = Path.Combine(parent, "plan");
        File.WriteAllText(file, "a file");
        Assert.Equal("A file named plan is already there; choose another name.", ProjectFolders.Make(file));
        Assert.Equal("a file", File.ReadAllText(file));

        // Under a file, no folder can be made.
        Assert.Equal(
            "That folder could not be made; check that its drive is there and has room, or choose another place for new projects.",
            ProjectFolders.Make(Path.Combine(file, "inside")));
    }

    [Theory]
    [InlineData(@"C:\")]
    [InlineData(@"d:\")]
    [InlineData("C:/")]
    public void A_drive_is_refused(string drive)
    {
        (FolderVerdict verdict, string words) = BroadFolders.Judge(drive, _places);

        Assert.Equal(FolderVerdict.Refused, verdict);
        Assert.Contains("is a whole drive: a model working there could read and change everything on it, so it cannot be a workspace", words, StringComparison.Ordinal);
    }

    [Fact]
    public void The_profile_and_what_holds_it_are_refused_whatever_their_case_or_trailing_separator_and_a_folder_inside_it_is_fine()
    {
        const string Words = " holds your whole user folder, with your settings and saved sign-ins, so it cannot be a workspace; choose a folder inside it.";

        Assert.Equal((FolderVerdict.Refused, Profile + Words), BroadFolders.Judge(Profile, _places));
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(Profile.ToUpperInvariant() + @"\", _places).Verdict);
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(Path.GetDirectoryName(Profile)!, _places).Verdict);
        Assert.Equal((FolderVerdict.Fine, string.Empty), BroadFolders.Judge(Path.Combine(Profile, "code", "game"), _places));
    }

    [Fact]
    public void Windows_the_programs_and_the_apps_own_folders_are_refused_inside_and_around_them()
    {
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(Path.Combine(Windows, "System32"), _places).Verdict);
        Assert.Contains("belongs to Windows or its installed programs", BroadFolders.Judge(Programs.ToLowerInvariant() + @"\\", _places).Words, StringComparison.Ordinal);
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(Path.GetDirectoryName(Data)!, _places).Verdict);
        Assert.Contains("holds AG1 Sharp's own files", BroadFolders.Judge(Path.Combine(Data, "journal"), _places).Words, StringComparison.Ordinal);
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(@"\\server\share\game", _places).Verdict);
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge("game", _places).Verdict);
    }

    [Fact]
    public void A_refused_place_reached_through_a_junction_or_its_short_name_is_refused_all_the_same()
    {
        string link = Path.Combine(_root, "looks-harmless");
        Run("mklink /J \"" + link + "\" \"" + Programs + "\"");
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(link, _places).Verdict);
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(Path.Combine(link, "Vendor"), _places).Verdict);

        // The short (8.3) form, where the volume keeps short names; where it does not, Windows answers with the long one.
        string shortForm = Run("for %I in (\"" + Programs + "\") do @echo %~sI").Trim();
        Assert.Equal(FolderVerdict.Refused, BroadFolders.Judge(shortForm, _places).Verdict);
        Assert.True(FolderPaths.Same(Programs, FolderPaths.Final(shortForm)), shortForm);
    }

    [Fact]
    public void Documents_itself_is_asked_about_once_more_and_a_folder_inside_it_is_not()
    {
        (FolderVerdict verdict, string words) = BroadFolders.Judge(Documents + @"\", _places);

        Assert.Equal(FolderVerdict.Wide, verdict);
        Assert.Equal("Everything in " + Documents + " would be open to the model, to read and to change; work there anyway?", words);
        Assert.Equal(FolderVerdict.Fine, BroadFolders.Judge(Path.Combine(Documents, "2d-test"), _places).Verdict);
    }

    /// <summary>Runs <paramref name="command"/> in cmd with no window and returns what it wrote.</summary>
    private static string Run(string command)
    {
        var start = new ProcessStartInfo("cmd.exe") { Arguments = "/d /c " + command, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, command + ": " + error);
        return output;
    }
}
