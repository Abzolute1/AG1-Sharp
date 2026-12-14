using System.Diagnostics;
using System.IO.Pipes;
using Ag1.Security.Windows.Ipc;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;

namespace Ag1.Security.Windows.Tests.Ipc;

/// <summary>
/// What the Host establishes about a client that asks for the owner role (design spec §7.5, revision 19,
/// S-P3-43 and B-P3-03): the client's process, captured at the connection; the installed client, held open and
/// recognised by its identity; and whether a process's console has a window, as a helper without a console finds
/// out.
/// </summary>
public sealed class OwnerEvidenceTests : IDisposable
{
    private readonly string _folder = TestManifest.CreateFolder("ag1s-owner-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public async Task The_client_of_a_pipe_is_captured_with_its_process_its_session_from_the_pipe_and_its_image()
    {
        string name = $"ag1s-test-owner-{Environment.ProcessId}";
        using NamedPipeServerStream server = UserPipe.CreateServer(name, firstInstance: true);
        Task waiting = server.WaitForConnectionAsync(Ct);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(Ct);
        await waiting;

        using ConnectedClient captured = ConnectedClient.Capture(server)!;

        Assert.Equal(Environment.ProcessId, captured.ProcessId);
        Assert.Equal(UserPipe.CurrentSessionId(), captured.SessionId);
        Assert.NotEqual(0, captured.SessionId);
        Assert.True(captured.StillRuns);
        Assert.True(captured.CreatedBeforeConnection);
        Assert.Equal(Environment.ProcessPath, captured.ImagePath, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_users_pipe_refuses_another_user_with_access_denied_and_opens_for_the_user()
    {
        string name = $"ag1s-test-other-user-{Environment.ProcessId}";
        using NamedPipeServerStream server = UserPipe.CreateServer(name, firstInstance: true);

        Assert.Equal(5, OtherUser.OpenPipe(name));
        Assert.Equal(0, OtherUser.OpenPipeAsSelf(name));
    }

    [Fact]
    public void A_held_file_can_be_started_but_not_written_renamed_or_deleted_and_is_known_by_its_identity()
    {
        string copy = Path.Combine(_folder, "where-copy.exe");
        string other = Path.Combine(_folder, "where-other.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), copy);
        File.Copy(copy, other);

        using (HeldFile held = HeldFile.Open(copy)!)
        {
            Assert.Equal(32, Refused(() => File.WriteAllBytes(copy, [1])));
            Assert.Equal(32, Refused(() => File.Move(copy, copy + ".moved")));
            Assert.Equal(32, Refused(() => File.Delete(copy)));
            using (Process started = Process.Start(new ProcessStartInfo(copy, "/?") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true })!)
            {
                started.StandardOutput.ReadToEnd();
                started.WaitForExit();
                Assert.Equal(0, started.ExitCode);
            }

            Assert.True(held.IsSameFile(copy));
            Assert.True(held.IsSameFile(copy.ToUpperInvariant()));
            Assert.False(held.IsSameFile(other));
            Assert.False(held.IsSameFile("where-copy.exe"));
            Assert.False(held.IsSameFile(Path.Combine(_folder, "missing.exe")));
        }

        File.Delete(copy);
        using HeldFile? gone = HeldFile.Open(copy);
        Assert.Null(gone);
    }

    [Fact]
    public void A_file_reached_through_a_link_is_neither_held_nor_recognised()
    {
        string real = Directory.CreateDirectory(Path.Combine(_folder, "real")).FullName;
        string copy = Path.Combine(real, "where-copy.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), copy);
        string link = Path.Combine(_folder, "link");
        TestWorkspace.CreateJunction(link, real);
        try
        {
            using HeldFile held = HeldFile.Open(copy)!;

            using HeldFile? throughLink = HeldFile.Open(Path.Combine(link, "where-copy.exe"));
            Assert.Null(throughLink);
            Assert.False(held.IsSameFile(Path.Combine(link, "where-copy.exe")));
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    [Fact]
    public void The_helper_finds_no_window_for_a_console_made_without_one_nor_for_a_process_that_has_ended()
    {
        using Process noWindow = Process.Start(new ProcessStartInfo(ProbeToolchain.ProbePath, "hang") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        try
        {
            Assert.StartsWith("PID ", noWindow.StandardOutput.ReadLine(), StringComparison.Ordinal);

            Assert.False(ConsoleWindowCheck.InHelper(ProbeToolchain.ProbePath, "console-check --pid", noWindow.Id, TimeSpan.FromSeconds(10)));
        }
        finally
        {
            noWindow.Kill();
            noWindow.WaitForExit();
        }

        Assert.False(ConsoleWindowCheck.InHelper(ProbeToolchain.ProbePath, "console-check --pid", noWindow.Id, TimeSpan.FromSeconds(10)));
        Assert.False(ConsoleWindowCheck.InHelper(Path.Combine(_folder, "missing.exe"), "console-check --pid", Environment.ProcessId, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void The_helper_finds_the_window_of_a_console_that_has_one_even_when_it_is_hidden()
    {
        // ShellExecute gives a console program a console of its own, with a window; hidden, so nothing shows.
        using Process withWindow = Process.Start(new ProcessStartInfo(ProbeToolchain.ProbePath, "hang") { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden })!;
        try
        {
            // The new console is made while the child starts; the helper is asked again until it is there.
            long start = TimeProvider.System.GetTimestamp();
            bool found = false;
            while (!found && TimeProvider.System.GetElapsedTime(start) < TimeSpan.FromSeconds(10))
            {
                found = ConsoleWindowCheck.InHelper(ProbeToolchain.ProbePath, "console-check --pid", withWindow.Id, TimeSpan.FromSeconds(10));
            }

            Assert.True(found);
        }
        finally
        {
            withWindow.Kill();
            withWindow.WaitForExit();
        }
    }

    private static int Refused(Action action) => Assert.ThrowsAny<IOException>(action).HResult & 0xFFFF;
}
