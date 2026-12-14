using Ag1.Security.Windows.Launching;

namespace Ag1.Host.Tests.Sandboxes;

/// <summary>
/// 2026-12-11: the Host looks for a program the sandbox did not find where a run with the user's full rights would, before the Kernel
/// offers one: the search directories and granted toolchains, then the user's PATH, with PATHEXT. The name is what a contained command
/// printed, so it is looked for only in the PATH's folders on local fixed drives: a full path elsewhere, a relative, UNC or device
/// path is not found and nothing is asked of the file system for it, so whether a rerun is offered tells nothing of the user's files.
/// </summary>
public sealed class FullRightsProgramsTests
{
    private const string Extensions = ".COM;.EXE;.BAT;.CMD";
    private const string UserPath = @"C:\Program Files\nodejs;C:\Users\u\AppData\Roaming\npm;C:\tools\;\\server\share\bin;Z:\mapped";

    private static readonly HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase)
    {
        @"C:\Program Files\nodejs\node.exe",
        @"C:\Program Files\nodejs\notes.txt",
        @"C:\Users\u\AppData\Roaming\npm\npm.cmd",
        @"C:\tools\rg.exe",
        @"C:\Users\u\Documents\x.pdf",
        @"C:\Users\u\Documents\secret.exe",
        @"\\server\share\bin\remote.exe",
        @"Z:\mapped\mapped.exe",
    };

    [Theory]
    [InlineData("node")]
    [InlineData("node.exe")]
    [InlineData("NPM")]
    [InlineData("rg")]
    [InlineData(@"C:\tools\rg.exe")]
    [InlineData(@"c:\TOOLS\rg")]
    [InlineData("C:/tools/rg.exe")]
    [InlineData(@"C:\Program Files\nodejs\..\..\tools\rg.exe")]
    public void A_program_on_the_users_path_or_named_by_its_full_path_in_a_path_folder_is_found(string name) =>
        Assert.True(Finds(name, out _));

    [Theory]
    [InlineData("tail")]
    [InlineData("nmp")]
    [InlineData("notes.txt")]
    [InlineData(@"C:\Program Files\nodejs\notes.txt")]
    [InlineData(@"C:\Users\u\Documents\x.pdf")]
    [InlineData(@"C:\Users\u\Documents\secret.exe")]
    [InlineData(@"C:\Users\u\Documents\secret")]
    [InlineData(@"C:\tools\..\Users\u\Documents\secret.exe")]
    [InlineData(@"tools\rg.exe")]
    [InlineData(@".\rg.exe")]
    [InlineData(@"ws:\rg.exe")]
    [InlineData("..")]
    [InlineData("r*")]
    [InlineData("")]
    public void A_name_outside_the_path_folders_a_relative_path_or_a_non_program_is_not_found(string name) =>
        Assert.False(Finds(name, out _));

    [Theory]
    [InlineData(@"\\server\share\bin\remote.exe")]
    [InlineData(@"\\server\share\bin\remote")]
    [InlineData(@"\\?\C:\tools\rg.exe")]
    [InlineData(@"\\.\C:\tools\rg.exe")]
    [InlineData(@"Z:\mapped\mapped.exe")]
    [InlineData("remote")]
    [InlineData("mapped")]
    public void A_unc_device_or_network_drive_path_is_not_found_and_nothing_is_asked_of_it(string name)
    {
        Assert.False(Finds(name, out List<string> asked));
        Assert.DoesNotContain(asked, static file => file.StartsWith(@"\\", StringComparison.Ordinal) || file.StartsWith("Z:", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Only_the_extensions_of_pathext_are_tried_and_a_relative_folder_on_the_path_is_skipped()
    {
        Assert.False(FullRightsPrograms.Finds("npm", @"C:\Users\u\AppData\Roaming\npm", ".EXE", Files.Contains, static _ => true));
        Assert.True(FullRightsPrograms.Finds("npm", @"C:\Users\u\AppData\Roaming\npm", null, Files.Contains, static _ => true));
        Assert.False(FullRightsPrograms.Finds("rg", @"tools;relative\tools", Extensions, static _ => true, static _ => true));
    }

    [Fact]
    public void The_path_is_the_one_the_run_with_full_rights_gets() =>
        Assert.Equal(@"C:\granted;C:\Windows\system32;C:\tools", UserTier.PathOf([@"C:\granted", @"C:\Windows\system32"], @"C:\Windows\System32;;C:\tools"));

    /// <summary>Looks with the files above, C: as the one fixed drive, and records every file asked about.</summary>
    private static bool Finds(string name, out List<string> asked)
    {
        var seen = new List<string>();
        asked = seen;
        return FullRightsPrograms.Finds(
            name,
            UserPath,
            Extensions,
            file =>
            {
                seen.Add(file);
                return Files.Contains(file);
            },
            static folder => folder.StartsWith("C:", StringComparison.OrdinalIgnoreCase));
    }
}
