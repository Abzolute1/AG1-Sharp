using System.Diagnostics;
using System.Text;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Host.Sessions;
using Ag1.Kernel.Context;
using Ag1.Security.Windows.Paths;
using Ag1.Testing.Manifest;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// Finding and reading a workspace's project instructions (2026-12-10): <c>AGENTS.md</c> before <c>CLAUDE.md</c>, whatever their case, only
/// as regular files in the root of the granted folder; a directory or a junction of that name is passed over; a file that is not UTF-8
/// text is found but given to nobody, with the reason; a file larger than the cap is given in part. (A file symbolic link needs a
/// privilege the test account lacks; it is a reparse point as a junction is, and is passed over by the same test of the entry.)
/// </summary>
public sealed class ProjectInstructionsFileTests : IDisposable
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-instructions-");

    public void Dispose() => TestManifest.DeleteFolder(_root);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Folder(string name = "project") => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static WorkspaceGrant Grant(string folder)
    {
        (ulong volume, UInt128 fileId) identity;
        using (SafeFileHandle root = NtFile.OpenDirectoryByPath(folder))
        {
            identity = NtFile.Identity(root);
        }

        return new WorkspaceGrant(new WorkspaceId(1), folder, identity.volume, identity.fileId, "S-1-15-3-1", "S-1-15-3-2", "profile", "D:");
    }

    private static void Run(string arguments)
    {
        var start = new ProcessStartInfo("cmd.exe", ["/d", "/c", .. arguments.Split(' ')]) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"{arguments} failed: {process.StandardError.ReadToEnd()}");
    }

    [Fact]
    public void A_folder_with_neither_file_has_no_instructions()
    {
        string folder = Folder();
        File.WriteAllText(Path.Combine(folder, "README.md"), "Read me.");

        Assert.Null(ProjectInstructionsFile.Read(Grant(folder)));
    }

    [Fact]
    public async Task Agents_md_is_read_whole_and_claude_md_is_the_fallback_and_agents_md_wins_when_both_are_there()
    {
        string agents = Folder("agents");
        string claude = Folder("claude");
        string both = Folder("both");
        await File.WriteAllTextAsync(Path.Combine(agents, "AGENTS.md"), "Use pnpm.\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(claude, "CLAUDE.md"), "Use cargo.\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(both, "AGENTS.md"), "From AGENTS.\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(both, "CLAUDE.md"), "From CLAUDE.\n", Ct);

        InstructionsRead? one = ProjectInstructionsFile.Read(Grant(agents));
        InstructionsRead? two = ProjectInstructionsFile.Read(Grant(claude));
        InstructionsRead? three = ProjectInstructionsFile.Read(Grant(both));

        Assert.Equal(("AGENTS.md", 10L, "Use pnpm.", (string?)null), (one?.File, one?.Bytes ?? 0, one?.Found.Loaded?.Text, one?.Problem));
        Assert.Equal(("CLAUDE.md", "Use cargo."), (two?.File, two?.Found.Loaded?.Text));
        Assert.Equal(("AGENTS.md", "From AGENTS."), (three?.File, three?.Found.Loaded?.Text));
        Assert.Equal(new Contracts.Ipc.InstructionsBody("AGENTS.md", 10, 10), one!.Body);
    }

    [Fact]
    public async Task The_name_matches_whatever_its_case_and_keeps_the_folders_spelling()
    {
        string folder = Folder();
        await File.WriteAllTextAsync(Path.Combine(folder, "agents.MD"), "Lower case.\n", Ct);

        InstructionsRead? read = ProjectInstructionsFile.Read(Grant(folder));

        Assert.Equal(("agents.MD", "Lower case."), (read?.File, read?.Found.Loaded?.Text));
        Assert.Contains("Project instructions from agents.MD,", read!.Found.Loaded!.Framed(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_in_a_subfolder_is_not_the_projects()
    {
        string folder = Folder();
        Directory.CreateDirectory(Path.Combine(folder, "docs"));
        await File.WriteAllTextAsync(Path.Combine(folder, "docs", "AGENTS.md"), "Nested.\n", Ct);

        Assert.Null(ProjectInstructionsFile.Read(Grant(folder)));
    }

    [Fact]
    public async Task A_file_larger_than_the_cap_is_given_in_part_and_says_how_large_it_is()
    {
        string folder = Folder();
        string text = string.Concat(Enumerable.Repeat(new string('r', 79) + "\n", 400));
        await File.WriteAllTextAsync(Path.Combine(folder, "AGENTS.md"), text, Ct);

        InstructionsRead read = ProjectInstructionsFile.Read(Grant(folder))!;

        Assert.Equal((32_000L, true), (read.Bytes, read.Found.Loaded!.Cut));
        Assert.Equal(ProjectInstructions.MaxBytes / 80 * 80, read.Found.Loaded.SentBytes);
        Assert.Equal(new Contracts.Ipc.InstructionsBody("AGENTS.md", 32_000, ProjectInstructions.MaxBytes / 80 * 80), read.Body);
    }

    [Fact]
    public async Task A_file_that_is_not_utf8_text_is_found_and_given_to_nobody_with_the_reason()
    {
        string folder = Folder();
        await File.WriteAllTextAsync(Path.Combine(folder, "AGENTS.md"), "Use pnpm.\n", Encoding.Unicode, Ct);
        await File.WriteAllTextAsync(Path.Combine(folder, "CLAUDE.md"), "Not this one either.\n", Ct);

        InstructionsRead read = ProjectInstructionsFile.Read(Grant(folder))!;

        Assert.Equal(("AGENTS.md", (ProjectInstructions?)null, "it is not UTF-8 text"), (read.File, read.Found.Loaded, read.Problem));
        Assert.Equal("it is not UTF-8 text", read.Body.Problem);
    }

    [Fact]
    public async Task A_directory_of_that_name_is_passed_over_for_the_file_after_it()
    {
        string folder = Folder();
        Directory.CreateDirectory(Path.Combine(folder, "AGENTS.md"));
        await File.WriteAllTextAsync(Path.Combine(folder, "AGENTS.md", "inner.md"), "Inner.\n", Ct);
        await File.WriteAllTextAsync(Path.Combine(folder, "CLAUDE.md"), "Inside.\n", Ct);

        InstructionsRead? read = ProjectInstructionsFile.Read(Grant(folder));

        Assert.Equal(("CLAUDE.md", "Inside."), (read?.File, read?.Found.Loaded?.Text));
    }

    [Fact]
    public async Task A_junction_of_that_name_to_a_folder_outside_is_passed_over()
    {
        string folder = Folder();
        string outside = Folder("outside");
        await File.WriteAllTextAsync(Path.Combine(outside, "AGENTS.md"), "Outside.\n", Ct);
        Run($"mklink /J {Path.Combine(folder, "AGENTS.md")} {outside}");
        Run($"mklink /J {Path.Combine(folder, "CLAUDE.md")} {outside}");

        InstructionsRead? read = ProjectInstructionsFile.Read(Grant(folder));

        // The links go first, so that the folder is removed without following them.
        Directory.Delete(Path.Combine(folder, "AGENTS.md"));
        Directory.Delete(Path.Combine(folder, "CLAUDE.md"));
        Assert.Null(read);
    }
}
