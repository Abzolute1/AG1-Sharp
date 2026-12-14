using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Authority;
using Ag1.Domain.Canonical;
using Ag1.Domain.Containment;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Security.Windows.Launching;
using Ag1.Security.Windows.Paths;
using Ag1.Security.Windows.Tests.Support;
using Ag1.ToolHost.Execution;
using Ag1.ToolHost.Tools;
using Ag1.Tools;
using Ag1.Tools.Catalog;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Support;

/// <summary>
/// Runs the tools in this process on a real workspace handle over a temporary directory: the tool host's own
/// code path from <c>tool.execute</c> to <c>tool.result</c>, without the container around it.
/// </summary>
internal sealed class ToolBench : IDisposable
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();
    private static readonly Lazy<IReadOnlyList<InterpreterIdentity>> SystemInterpreters = new(ResolveInterpreters);

    private readonly WorkspaceHandle _workspace;

    public ToolBench()
    {
        _workspace = Files.Open();
    }

    /// <summary>The workspace directory and a directory beside it that no tool may reach.</summary>
    public TestWorkspace Files { get; } = new();

    /// <summary>The workspace handle the tools run with, for the tool host's internals that take one (the source revision).</summary>
    public WorkspaceHandle Workspace => _workspace;

    /// <summary>Called with every output chunk as it arrives, for tests that act while a tool runs.</summary>
    public Action<ToolOutputChunk>? OnOutput { get; set; }

    /// <summary>The interpreters the tool host is configured with; this machine's own unless a test says otherwise.</summary>
    public IReadOnlyList<InterpreterIdentity> Configured { get; set; } = SystemInterpreters.Value;

    /// <summary>Windows PowerShell and cmd as they are on this machine, with their digests.</summary>
    public static IReadOnlyList<InterpreterIdentity> Interpreters => SystemInterpreters.Value;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Runs <paramref name="tool"/> with <paramref name="arguments"/> given as JSON text.</summary>
    public Task<ToolRun> RunAsync(string tool, string arguments, ContainmentTier tier = ContainmentTier.Write, int timeoutMs = 120_000, ITool? more = null) =>
        RunUntilAsync(tool, arguments, tier, timeoutMs, Ct, more);

    /// <summary>Runs a tool that the Host withdraws when <paramref name="cancel"/> fires.</summary>
    public async Task<ToolRun> RunUntilAsync(string tool, string arguments, ContainmentTier tier, int timeoutMs, CancellationToken cancel, ITool? more = null)
    {
        byte[] canonical = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments));
        var call = new ToolExecuteBody(
            new OperationId(1),
            new TicketId(2),
            tool,
            Convert.ToBase64String(canonical),
            ActionDigests.ComputeArgsDigest(tool, canonical),
            Sha256Digest.Compute("action"u8),
            timeoutMs,
            CommandDigestOf(tool, canonical, timeoutMs, Configured));
        return await RunCallAsync(call, tier, cancel, more);
    }

    /// <summary>
    /// The command digest a Host binds for a call (plan revision 30), derived as the catalog derives it from the
    /// arguments, the interpreters and the time limit; null for a tool that starts no process.
    /// </summary>
    public static Sha256Digest? CommandDigestOf(string tool, byte[] canonical, int timeoutMs, IReadOnlyList<InterpreterIdentity> interpreters)
    {
        using JsonDocument arguments = JsonDocument.Parse(canonical);
        JsonElement root = arguments.RootElement;
        if (string.Equals(tool, ToolNames.Check, StringComparison.Ordinal))
        {
            // As the Kernel binds a check (plan revision 40, C3): the program pinned under program:<name>, and cmd for a script.
            var invocation = new VerifierInvocation(
                root.GetProperty("verifier").GetString()!,
                root.GetProperty("kind").GetString()!,
                root.GetProperty("program").GetString()!,
                [.. root.GetProperty("arguments").EnumerateArray().Select(static argument => argument.GetString()!)],
                root.TryGetProperty("cwd", out JsonElement within) ? within.GetString() : null);
            InterpreterIdentity? program = interpreters.FirstOrDefault(interpreter => string.Equals(interpreter.Shell, invocation.PinnedName, StringComparison.Ordinal));
            InterpreterIdentity? cmd = interpreters.FirstOrDefault(static interpreter => string.Equals(interpreter.Shell, "cmd", StringComparison.Ordinal));
            return program is null || (invocation.ThroughCmd && cmd is null) ? null : invocation.Binding(program, cmd, timeoutMs).Digest;
        }

        bool job = string.Equals(tool, ToolNames.Job, StringComparison.Ordinal);
        if (job && !string.Equals(root.GetProperty("action").GetString(), "start", StringComparison.Ordinal))
        {
            return null;
        }

        if (!job && !string.Equals(tool, ToolNames.Shell, StringComparison.Ordinal))
        {
            return null;
        }

        // A job is bound as shell is, with its lifetime as its time limit (plan revision 51, J1).
        timeoutMs = job ? ToolLimits.JobLifetimeMs : timeoutMs;

        string shell = root.TryGetProperty("shell", out JsonElement named) ? named.GetString()! : ShellInvocation.PowerShell;
        string? cwd = root.TryGetProperty("cwd", out JsonElement directory) ? directory.GetString() : null;
        return interpreters.FirstOrDefault(interpreter => string.Equals(interpreter.Shell, shell, StringComparison.Ordinal)) is { } found
            ? ShellInvocation.Binding(found, root.GetProperty("command").GetString()!, cwd, timeoutMs).Digest
            : null;
    }

    /// <summary>A runner on this bench's workspace, as the tool host's entry point builds it; a tool of <paramref name="more"/> replaces the one of its name.</summary>
    public ToolRunner CreateRunner(ContainmentTier tier, params ITool[] more) =>
        new(_workspace, ToolHostConfig.For(Files.Grant, tier, contained: false, Configured), TimeProvider.System, [.. ToolSet.All().Where(tool => !more.Any(other => string.Equals(other.Name, tool.Name, StringComparison.Ordinal))), .. more]);

    /// <summary>The bytes of a file of the workspace.</summary>
    public byte[] Bytes(string relativePath) => File.ReadAllBytes(Path.Combine(Files.Root, relativePath));

    /// <summary>Puts a file with exactly these bytes into the workspace.</summary>
    public void Put(string relativePath, byte[] content) => File.WriteAllBytes(Path.Combine(Files.Root, relativePath), content);

    /// <summary>Puts a file beside the workspace, where no tool may reach.</summary>
    public void PutOutside(string name, string content) => File.WriteAllText(Path.Combine(Files.Outside, name), content);

    /// <summary>The text of a file beside the workspace.</summary>
    public string Outside(string name) => File.ReadAllText(Path.Combine(Files.Outside, name));

    /// <summary>Runs a call exactly as given, for calls a Host would never send.</summary>
    public async Task<ToolRun> RunCallAsync(ToolExecuteBody call, ContainmentTier tier, CancellationToken cancel, ITool? more = null)
    {
        ToolRunner runner = more is null ? CreateRunner(tier) : CreateRunner(tier, more);
        var streams = new Dictionary<string, MemoryStream>(StringComparer.Ordinal);
        long expectedSeq = 0;
        (ToolStatus status, int? exitCode, byte[] bytes) = await runner.RunAsync(
            call,
            (chunk, _) =>
            {
                Assert.Equal(expectedSeq++, chunk.Seq);
                Assert.InRange(chunk.Data.Length, 1, ToolOutputChunk.MaxBytes);
                if (!streams.TryGetValue(chunk.Stream, out MemoryStream? stream))
                {
                    streams[chunk.Stream] = stream = new MemoryStream();
                }

                stream.Write(chunk.Data.Span);
                OnOutput?.Invoke(chunk);
                return ValueTask.CompletedTask;
            },
            cancel);

        ToolReceipt receipt = ToolReceiptCodec.Decode(bytes);
        var collected = streams.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToArray(), StringComparer.Ordinal);

        // Whatever the tool did, its receipt accounts for exactly the bytes it sent.
        Assert.Equal(collected.Keys.Order(StringComparer.Ordinal), receipt.Streams.Select(static stream => stream.Name).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.All(receipt.Streams, stream => Assert.Equal((stream.Bytes, stream.Sha256), ((long)collected[stream.Name].Length, Sha256Digest.Compute(collected[stream.Name]))));
        Assert.Equal(call.Tool, receipt.Tool);
        return new ToolRun(status, exitCode, receipt, collected, Catalog.Render(receipt, ToolReceiptCodec.Digest(bytes)));
    }

    /// <summary>
    /// Runs a web tool in the network tier with <paramref name="egress"/> standing in for the Host's egress (plan revision
    /// 76, C21) and <paramref name="time"/> as its clock.
    /// </summary>
    public async Task<ToolRun> RunWebAsync(string tool, string arguments, IEgressChannel egress, TimeProvider time, ToolRunner? runner = null)
    {
        byte[] canonical = CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments));
        var call = new ToolExecuteBody(new OperationId(1), new TicketId(2), tool, Convert.ToBase64String(canonical), ActionDigests.ComputeArgsDigest(tool, canonical), Sha256Digest.Compute("action"u8), 60_000, null);
        runner ??= WebRunner(time);
        (ToolStatus status, int? exitCode, byte[] bytes) = await runner.RunAsync(call, static (_, _) => ValueTask.CompletedTask, Ct, egress);
        ToolReceipt receipt = ToolReceiptCodec.Decode(bytes);
        return new ToolRun(status, exitCode, receipt, new Dictionary<string, byte[]>(StringComparer.Ordinal), Catalog.Render(receipt, ToolReceiptCodec.Digest(bytes)));
    }

    /// <summary>A runner in the network tier, kept to run several calls against one tool host's state.</summary>
    public ToolRunner WebRunner(TimeProvider time) =>
        new(_workspace, ToolHostConfig.For(Files.Grant, ContainmentTier.WriteNet, contained: false, Configured), time, ToolSet.All());

    public void Dispose()
    {
        _workspace.Dispose();
        Files.Dispose();
    }

    private static IReadOnlyList<InterpreterIdentity> ResolveInterpreters()
    {
        string system = Environment.SystemDirectory;
        return
        [
            Identify("powershell", Path.Combine(system, "WindowsPowerShell", "v1.0", "powershell.exe")),
            Identify("cmd", Path.Combine(system, "cmd.exe")),
        ];
    }

    /// <summary>The file at <paramref name="path"/> pinned under <paramref name="shell"/>, as the Host pins it.</summary>
    public static InterpreterIdentity Identify(string shell, string path)
    {
        using PinnedExecutable pinned = PinnedExecutable.Pin(path);
        return new InterpreterIdentity(shell, pinned.Path, pinned.Sha256, pinned.VolumeSerial, pinned.FileIdHex, pinned.Size);
    }
}
