using Ag1.Domain.Containment;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Tests.Support;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// The host-control tier T4, a command run with the user's full rights (2026-12-03): no container, the user's own token with
/// every privilege removed, still in a job with its limits read back and journaled; the user's profile and search path, and no
/// other variable of the Host's, so that a key the Host was started with does not reach the command.
/// </summary>
public sealed class UserTierTests
{
    private const string HostOnly = "AG1S_ACCESS_TEST_KEY";

    [Fact]
    public async Task A_launch_in_T4_runs_as_the_user_in_a_job_with_the_user_s_profile_and_none_of_the_Host_s_other_variables()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        WorkspaceGrant grant = await fixture.GrantWorkspaceAsync();
        Environment.SetEnvironmentVariable(HostOnly, "not-for-the-command");
        try
        {
            RunResult run = await fixture.RunAsync(ContainmentFixture.Request(grant, ContainmentTier.HostControl, fixture.NewSession(), "cmd.exe", "/c", "set"));

            Assert.True(run.Exit.ExitCode == 0, run.Error);
            Assert.False(run.Receipt.TokenFacts.IsAppContainer);
            Assert.Null(run.Receipt.TokenFacts.ContainerSid);
            Assert.True(run.Receipt.TokenFacts.InJob);
            Assert.False(run.Receipt.TokenFacts.IsElevated);
            Assert.Contains("USERPROFILE=" + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), run.Lines, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("AG1S_TIER=T4", run.Lines, StringComparer.Ordinal);
            Assert.DoesNotContain(run.Lines, static line => line.StartsWith(HostOnly, StringComparison.OrdinalIgnoreCase));

            // Without the owner's switch (GitHub stage 2) the command finds no GitHub sign-in.
            Assert.Contains("GIT_CONFIG_KEY_0=credential.https://github.com.helper", run.Lines, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(run.Lines, static line => line.StartsWith("GH_CONFIG_DIR=", StringComparison.OrdinalIgnoreCase) && line.EndsWith("no-github", StringComparison.OrdinalIgnoreCase));
            Assert.Contains("GIT_TERMINAL_PROMPT=0", run.Lines, StringComparer.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostOnly, null);
        }
    }

    [Fact]
    public async Task The_normal_user_environment_carries_java_home_to_an_installed_local_tool()
    {
        await using ContainmentFixture fixture = await ContainmentFixture.CreateAsync();
        var variables = UserTier.Variables(
            fixture.NewSession(), [], added: null,
            name => string.Equals(name, "JAVA_HOME", StringComparison.Ordinal) ? @"C:\Users\you\Tools\Java\jdk-25.0.5.1+2" : null);

        Assert.Equal(@"C:\Users\you\Tools\Java\jdk-25.0.5.1+2", variables["JAVA_HOME"]);
    }

    [Fact]
    public void Without_the_owners_switch_git_gives_github_no_credential_and_reads_its_ssh_addresses_as_https()
    {
        // A helper of the user's that would hand out a password, standing in for the user's real one; no store of the owner's is read.
        DirectoryInfo folder = Directory.CreateTempSubdirectory("ag1s-usertier-");
        try
        {
            Check(folder.FullName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static void Check(string root)
    {
        string global = Path.Combine(root, "gitconfig");
        File.WriteAllText(global, "[credential]\n\thelper = \"!f() { echo username=me; echo password=leaked; }; f\"\n");
        string empty = Path.Combine(root, "empty");
        Directory.CreateDirectory(empty);
        IReadOnlyDictionary<string, string> without = UserTier.WithoutGitHub(empty);

        string signedIn = Git(root, global, null, "protocol=https\nhost=github.com\n\n", "credential", "fill");
        string kept = Git(root, global, without, "protocol=https\nhost=github.com\n\n", "credential", "fill");
        string elsewhere = Git(root, global, without, "protocol=https\nhost=gitlab.example\n\n", "credential", "fill");
        string url = Git(root, global, without, null, "ls-remote", "--get-url", "git@github.com:octo/hello.git");

        Assert.Contains("password=leaked", signedIn, StringComparison.Ordinal);
        Assert.DoesNotContain("leaked", kept, StringComparison.Ordinal);
        Assert.Contains("password=leaked", elsewhere, StringComparison.Ordinal);
        Assert.Equal("https://github.com/octo/hello.git", url.Trim());
        Assert.Equal(empty, without["GH_CONFIG_DIR"]);
    }

    private static string Git(string directory, string global, IReadOnlyDictionary<string, string>? variables, string? input, params string[] arguments)
    {
        string git = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd", "git.exe") }
            .Concat((Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static path => Path.Combine(path, "git.exe")))
            .FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("This test runs the machine's git.exe, and none was found.");
        var start = new System.Diagnostics.ProcessStartInfo(git) { WorkingDirectory = directory, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = global;
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GCM_INTERACTIVE"] = "never";
        foreach (KeyValuePair<string, string> variable in variables ?? new Dictionary<string, string>(StringComparer.Ordinal))
        {
            start.Environment[variable.Key] = variable.Value;
        }

        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start)!;
        process.StandardInput.Write(input ?? string.Empty);
        process.StandardInput.Close();
        string output = process.StandardOutput.ReadToEnd();
        _ = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return output;
    }
}
