using System.Diagnostics;
using System.Text;
using Ag1.Host.Tests.Mcp.Catalog.Support;

namespace Ag1.Host.Tests.GitHub.Git;

/// <summary>
/// A stand-in for github.com's git service (GitHub stage 2): a bare repository on disk served by the machine's real git, through
/// <c>git receive-pack --stateless-rpc</c> and <c>git upload-pack --stateless-rpc</c> fed exactly the bytes the Host sends, behind the
/// addresses GitHub answers at. A work repository beside it is what the folder holds. Every git run here has no system or user
/// configuration and no prompt, so nothing of the machine's own git setup is read or used.
/// </summary>
internal sealed class GitServer : IDisposable
{
    /// <summary>The repository, as GitHub names it.</summary>
    public const string Repository = "octo/hello";

    /// <summary>The machine's git.</summary>
    public static readonly string Git = FindGit();

    private const string Base = "https://github.com/octo/hello.git";

    public GitServer(ScriptedWeb web)
    {
        Run(Folder.Path, "init", "--quiet", "--bare", "-b", "main", Bare);
        Run(Folder.Path, "init", "--quiet", "-b", "main", Work);
        Commit("readme.md", "Hello\n", "First commit");
        Run(Work, "push", "--quiet", Bare, "main");
        foreach (string service in (ReadOnlySpan<string>)["git-receive-pack", "git-upload-pack"])
        {
            string name = service;
            web.Serve(Base + "/info/refs?service=" + name, _ => Answer(Advertise(name)));
            web.Serve(Base + "/" + name, request => Answer(Serve(name, request.Body?.ToArray() ?? [])));
        }
    }

    /// <summary>The folder both repositories live in.</summary>
    public TestFolder Folder { get; } = new();

    /// <summary>GitHub's side.</summary>
    public string Bare => Path.Combine(Folder.Path, "hello.git");

    /// <summary>The folder's repository.</summary>
    public string Work => Path.Combine(Folder.Path, "work");

    /// <summary>Writes <paramref name="file"/> in the work repository and commits it; answers the commit.</summary>
    public string Commit(string file, string content, string message)
    {
        File.WriteAllText(Path.Combine(Work, file), content);
        Run(Work, "add", file);
        Run(Work, "-c", "user.name=Test", "-c", "user.email=test@example.invalid", "commit", "--quiet", "-m", message);
        return Head(Work, "HEAD");
    }

    /// <summary>What <paramref name="name"/> names in the repository at <paramref name="directory"/>; null when nothing.</summary>
    public static string? HeadOrNull(string directory, string name)
    {
        (int exit, byte[] output) = Start(directory, null, "rev-parse", "--verify", "-q", name);
        return exit == 0 ? Encoding.ASCII.GetString(output).Trim() : null;
    }

    /// <summary>What <paramref name="name"/> names in the repository at <paramref name="directory"/>.</summary>
    public static string Head(string directory, string name) => HeadOrNull(directory, name) ?? throw new InvalidOperationException(name + " names nothing in " + directory);

    /// <summary>Runs git in <paramref name="directory"/>; answers its standard output.</summary>
    public static byte[] Run(string directory, params string[] arguments)
    {
        (int exit, byte[] output) = Start(directory, null, arguments);
        Assert.True(exit == 0, "git " + string.Join(' ', arguments) + " failed");
        return output;
    }

    /// <summary>The commits of <paramref name="ids"/> as <c>git cat-file --batch</c> gives them, from the work repository.</summary>
    public (string Id, ReadOnlyMemory<byte> Raw)[] Raw(params string[] ids) =>
        [.. ids.Select(id => (id, (ReadOnlyMemory<byte>)Run(Work, "cat-file", "commit", id)))];

    /// <summary>A bundle of <paramref name="branch"/> without what <paramref name="not"/> names, as the container's git makes it.</summary>
    public byte[] Bundle(string branch, params string[] not)
    {
        string file = Path.Combine(Folder.Path, "out-" + branch.Replace('/', '-') + ".bundle");
        Run(Work, ["bundle", "create", "-q", file, "refs/heads/" + branch, .. not.Length == 0 ? Array.Empty<string>() : ["--not", .. not]]);
        return File.ReadAllBytes(file);
    }

    /// <summary>Runs git in <paramref name="directory"/> with <paramref name="input"/> as its standard input.</summary>
    public static void RunWith(byte[] input, string directory, params string[] arguments)
    {
        (int exit, _) = Start(directory, input, arguments);
        Assert.True(exit == 0, "git " + string.Join(' ', arguments) + " failed");
    }

    public void Dispose()
    {
        // git makes its objects read-only; the folder goes all the same.
        foreach (string file in Directory.EnumerateFiles(Folder.Path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Folder.Dispose();
    }

    private static ScriptedWeb.Answer Answer(byte[] body) => new(200, string.Empty, [], body);

    private byte[] Advertise(string service)
    {
        var head = new StringBuilder();
        string line = "# service=" + service + "\n";
        head.Append((line.Length + 4).ToString("x4", System.Globalization.CultureInfo.InvariantCulture)).Append(line).Append("0000");
        (_, byte[] refs) = Start(Folder.Path, null, service[4..], "--stateless-rpc", "--advertise-refs", Bare);
        return [.. Encoding.ASCII.GetBytes(head.ToString()), .. refs];
    }

    private byte[] Serve(string service, byte[] body)
    {
        (_, byte[] output) = Start(Folder.Path, body, service[4..], "--stateless-rpc", Bare);
        return output;
    }

    private static (int Exit, byte[] Output) Start(string directory, byte[]? input, params string[] arguments)
    {
        var start = new ProcessStartInfo(Git) { WorkingDirectory = directory, RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_CONFIG_GLOBAL"] = "NUL";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        using Process git = Process.Start(start)!;
        using var output = new MemoryStream();

        // git's services read the whole request before they answer, so the request is written whole and then the answer read.
        if (input is not null)
        {
            git.StandardInput.BaseStream.Write(input);
        }

        git.StandardInput.Close();
        git.StandardOutput.BaseStream.CopyTo(output);
        git.WaitForExit();
        return (git.ExitCode, output.ToArray());
    }

    private static string FindGit()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "mingw64", "bin", "git.exe"),
            .. (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries).Select(static directory => Path.Combine(directory, "git.exe")),
        ];
        return candidates.FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("These tests serve a real repository with the machine's git.exe, and none was found.");
    }
}
