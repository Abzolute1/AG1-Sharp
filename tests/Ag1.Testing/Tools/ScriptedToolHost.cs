using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.StateMachines;
using Ag1.Domain.Tools;

namespace Ag1.Testing.Tools;

/// <summary>
/// The deterministic tool host of the tests (design spec §5.4, §10.4). It keeps a workspace in memory:
/// <c>read</c> and <c>write</c> (with its dry run and its compare-and-swap) work on it as the real tools do on
/// disk; every other tool answers what the test scripted for it. It remembers every call, and can be told to
/// die in the middle of one.
/// </summary>
public sealed class ScriptedToolHost : IToolHostClient
{
    private static readonly JsonElement Empty = JsonDocument.Parse("{}").RootElement.Clone();

    private readonly Lock _gate = new();
    private readonly List<ToolHostCall> _calls = [];
    private readonly Dictionary<string, Func<ScriptedCall, ValueTask<ToolHostResult>>> _handlers = new(StringComparer.Ordinal);

    /// <summary>Creates a tool host with an empty workspace.</summary>
    public ScriptedToolHost()
    {
        _handlers["read"] = call => ValueTask.FromResult(Read(call));
        _handlers["digest"] = call => ValueTask.FromResult(Digest(call));
        _handlers["identity"] = call => ValueTask.FromResult(Identity(call));
        _handlers["write"] = WriteAsync;
        _handlers["restore"] = call => ValueTask.FromResult(ScriptedRestore.Run(this, call));
        _handlers["shell"] = call => ValueTask.FromResult(Succeeded(call, "{\"output\":\"\"}", EffectFor(call)));
        _handlers["detect"] = call => ValueTask.FromResult(Detect(call));
        _handlers["check"] = call => RunAsync(call, "Passed!\n", exitCode: 0);
    }

    /// <summary>
    /// The calls of the model's tools, without the internal <c>digest</c> runs the harness makes to check files (plan
    /// revisions 36 and 38) and the internal <c>detect</c> of a check (revision 40).
    /// </summary>
    public IReadOnlyList<ToolHostCall> ToolCalls => [.. Calls.Where(static call => call.Tool is not ("digest" or "detect" or "identity"))];

    /// <summary>The files of the workspace: path to content.</summary>
    public IDictionary<string, string> Files { get; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>What the tool host says a session can run.</summary>
    public ToolHostEnvironment Environment { get; set; } = new(
        [ContainmentTier.ReadOnly, ContainmentTier.Write],
        [new InterpreterIdentity("powershell", @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", Sha256Digest.Compute("powershell"u8), VolumeSerial: 1, FileId: "00000000000000000000000000000001", Size: 10)]);

    /// <summary>
    /// Asked before each workspace revision is computed: an exception it returns is thrown instead, as the real tool
    /// host's client raises the tool host's own codes (plan revision 39). Null computes every revision.
    /// </summary>
    public Func<WorkspaceRevisionMode, Exception?>? RevisionFault { get; set; }

    /// <summary>How many workspace revisions were asked for.</summary>
    public int Revisions { get; private set; }

    /// <summary>Called with every call before anything is done for it, for tests that look at the journal at that moment.</summary>
    public Func<ToolHostCall, Task>? BeforeExecute { get; set; }

    /// <summary>Every call received so far, in order.</summary>
    public IReadOnlyList<ToolHostCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>The digest of text as the file tools see a file with that content.</summary>
    public static Sha256Digest DigestOf(string content) => Sha256Digest.Compute(Encoding.UTF8.GetBytes(content));

    /// <summary>The 64 hex digits of a digest, the form the file tools speak.</summary>
    public static string Hex(Sha256Digest digest) => digest.ToString()["sha256:".Length..];

    /// <summary>A result that did what was asked, with <paramref name="data"/> as the tool's own result.</summary>
    public static ToolHostResult Succeeded(ScriptedCall call, string data, EffectCertainty effect = EffectCertainty.None, TargetChange? target = null, IReadOnlyList<StreamSummary>? streams = null) =>
        Result(ToolStatus.Succeeded, new ToolReceipt(call.Call.Tool, effect, Error: null, target, streams ?? [], Json(data)));

    /// <summary>A result that failed with <paramref name="code"/> and changed nothing.</summary>
    public static ToolHostResult Failed(ScriptedCall call, ErrorCode code, string message, TargetChange? target = null) =>
        Result(ToolStatus.Failed, new ToolReceipt(call.Call.Tool, EffectCertainty.None, new ToolFailure(code.Value, code.Class, message), target, [], Empty));

    /// <summary>A pinned file of the session's environment: an interpreter, or a verifier's <c>program:</c> (plan revision 40, C2).</summary>
    public static InterpreterIdentity Pinned(string name, string path) =>
        new(name, path, Sha256Digest.Compute(Encoding.UTF8.GetBytes(path)), VolumeSerial: 1, FileId: Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..32], Size: path.Length);

    /// <summary>
    /// A command's run as the real <c>shell</c> and <c>check</c> answer it: <paramref name="output"/> sent on the
    /// <c>output</c> stream, then the receipt with the exit code, whether it was stopped, and the output's size and
    /// digest. A run stopped at its time limit or its output limit fails with that code, as the real tools do.
    /// </summary>
    public static async ValueTask<ToolHostResult> RunAsync(ScriptedCall call, string output, int? exitCode, bool timedOut = false, bool outputLimit = false)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(output);
        StreamSummary[] streams = [];
        if (bytes.Length > 0)
        {
            await call.Output.WriteAsync(new ToolOutputChunk("output", bytes, Seq: 0), call.Cancellation);
            streams = [new StreamSummary("output", bytes.Length, new Sha256Digest(SHA256.HashData(bytes)))];
        }

        string data = JsonSerializer.Serialize(
            new RunData(call.Call.Tool, timedOut || outputLimit ? null : exitCode, timedOut, outputLimit, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)), output),
            ScriptedJsonContext.Default.RunData);
        ToolFailure? error = timedOut ? new ToolFailure(ErrorCodes.ToolTimedOut.Value, ErrorCodes.ToolTimedOut.Class, "The command ran longer than its time limit and was stopped.")
            : outputLimit ? new ToolFailure(ErrorCodes.ToolOutputLimit.Value, ErrorCodes.ToolOutputLimit.Class, "The command wrote more than its output limit and was stopped.")
            : null;
        ToolStatus status = timedOut ? ToolStatus.TimedOut : outputLimit ? ToolStatus.OutputLimit : ToolStatus.Succeeded;
        return Result(status, new ToolReceipt(call.Call.Tool, EffectFor(call), error, null, streams, Json(data)), status == ToolStatus.Succeeded ? exitCode : null);
    }

    /// <summary>A result with the status and receipt given.</summary>
    public static ToolHostResult Result(ToolStatus status, ToolReceipt receipt, int? exitCode = null)
    {
        byte[] bytes = ToolReceiptCodec.Encode(receipt);
        return new ToolHostResult(status, exitCode, bytes, ToolReceiptCodec.Digest(bytes));
    }

    /// <summary>Answers every call of <paramref name="tool"/> with <paramref name="handler"/> from now on.</summary>
    public ScriptedToolHost On(string tool, Func<ScriptedCall, ValueTask<ToolHostResult>> handler)
    {
        _handlers[tool] = handler;
        return this;
    }

    /// <summary>
    /// Makes calls of <paramref name="tool"/> end as if the tool host had died in the middle of them: every call,
    /// or only those <paramref name="when"/> picks.
    /// </summary>
    public ScriptedToolHost Crash(string tool, Func<ScriptedCall, bool>? when = null) =>
        Instead(tool, when, static _ => throw new ToolException(ErrorCodes.ToolHostFailed, "The tool host ended before it answered."));

    /// <summary>
    /// Makes calls of <paramref name="tool"/> run until they are cancelled, after telling the test that one has
    /// started: every call, or only those <paramref name="when"/> picks.
    /// </summary>
    public ScriptedToolHost Hang(string tool, TaskCompletionSource started, Func<ScriptedCall, bool>? when = null) => Instead(tool, when, async call =>
    {
        started.TrySetResult();
        await Waiting.UntilCancelledAsync(call.Cancellation);
        throw new OperationCanceledException(call.Cancellation);
    });

    /// <inheritdoc />
    public ValueTask<ToolHostEnvironment> DescribeAsync(SessionId sessionId, WorkspaceId workspaceId, CancellationToken cancellationToken) => ValueTask.FromResult(Environment);

    /// <inheritdoc />
    public async ValueTask<ToolHostResult> ExecuteAsync(ToolHostCall call, IToolOutputSink output, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _calls.Add(call);
        }

        if (BeforeExecute is not null)
        {
            await BeforeExecute(call);
        }

        using JsonDocument arguments = JsonDocument.Parse(call.ArgsCanonical);
        var scripted = new ScriptedCall(call, arguments.RootElement.Clone(), output, cancellationToken);
        return _handlers.TryGetValue(call.Tool, out Func<ScriptedCall, ValueTask<ToolHostResult>>? handler)
            ? await handler(scripted)
            : Succeeded(scripted, "{}");
    }

    /// <inheritdoc />
    public ValueTask<WorkspaceRevision> GetWorkspaceRevisionAsync(SessionId sessionId, WorkspaceId workspaceId, WorkspaceRevisionMode mode, CancellationToken cancellationToken)
    {
        Revisions++;
        if (RevisionFault?.Invoke(mode) is { } fault)
        {
            throw fault;
        }

        KeyValuePair<string, string>[] counted = [.. Files.Where(file => !Ignored(file.Key))];
        string all = string.Join('\n', counted.OrderBy(static file => file.Key, StringComparer.Ordinal).Select(static file => file.Key + "\0" + file.Value));
        return ValueTask.FromResult(new WorkspaceRevision(DigestOf(all), counted.Length, counted.Sum(static file => (long)Encoding.UTF8.GetByteCount(file.Value))));
    }

    /// <summary>
    /// Whether the revision and the manifest leave <paramref name="path"/> out, as the real tool host does for a literal
    /// directory of <c>.ag1s/ignore</c> (a line ending in <c>/</c>): what a model that writes that file can hide.
    /// </summary>
    private bool Ignored(string path) =>
        Files.TryGetValue(".ag1s/ignore", out string? rules)
        && rules.Split('\n').Select(static line => line.Trim()).Any(line => line.Length > 1 && line.EndsWith('/') && path.StartsWith(line, StringComparison.Ordinal));

    /// <summary>The workspace's files that match <paramref name="globs"/>, as the real tool host answers (plan revision 39, V5).</summary>
    public ValueTask<WorkspaceManifest> GetWorkspaceManifestAsync(SessionId sessionId, WorkspaceId workspaceId, IReadOnlyList<string> globs, CancellationToken cancellationToken)
    {
        PathGlob[] parsed = [.. globs.Select(static glob => PathGlob.TryParse(glob, out PathGlob? one, out _) ? one! : throw new ToolException(ErrorCodes.ToolArgumentsInvalid, $"The glob '{glob}' is refused."))];
        ManifestEntry[] files = [.. Files
            .Where(file => !Ignored(file.Key) && parsed.Any(glob => glob.Matches(file.Key)))
            .OrderBy(static file => Encoding.UTF8.GetBytes(file.Key), Utf8.Order)
            .Select(static file => new ManifestEntry(file.Key, Hex(DigestOf(file.Value))))];
        return ValueTask.FromResult(new WorkspaceManifest(files, Files.Where(file => files.Any(entry => string.Equals(entry.Path, file.Key, StringComparison.Ordinal))).Sum(static file => (long)Encoding.UTF8.GetByteCount(file.Value))));
    }

    /// <summary>
    /// The programs the granted toolchains hold, by file name, which <see cref="PinProgramsAsync"/> pins (plan revision
    /// 45, R11). A pinned program joins <see cref="Environment"/>, as the Host pins it again at every later admission.
    /// </summary>
    public IDictionary<string, InterpreterIdentity> Toolchain { get; } = new Dictionary<string, InterpreterIdentity>(StringComparer.Ordinal);

    /// <summary>Every name asked to be pinned, in order.</summary>
    public IList<string> PinRequests { get; } = new List<string>();

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<InterpreterIdentity>> PinProgramsAsync(SessionId sessionId, WorkspaceId workspaceId, IReadOnlyList<string> programs, CancellationToken cancellationToken)
    {
        foreach (string program in programs)
        {
            PinRequests.Add(program);
        }

        InterpreterIdentity[] pinned = [.. programs.Where(Toolchain.ContainsKey).Select(name => Toolchain[name])];
        Environment = Environment with { Interpreters = [.. Environment.Interpreters.Where(known => !pinned.Any(added => string.Equals(added.Shell, known.Shell, StringComparison.Ordinal))), .. pinned] };
        return ValueTask.FromResult<IReadOnlyList<InterpreterIdentity>>(pinned);
    }

    private static EffectCertainty EffectFor(ScriptedCall call) =>
        call.Call.Tier >= ContainmentTier.Write ? EffectCertainty.Committed : EffectCertainty.None;

    private ScriptedToolHost Instead(string tool, Func<ScriptedCall, bool>? when, Func<ScriptedCall, ValueTask<ToolHostResult>> handler)
    {
        Func<ScriptedCall, ValueTask<ToolHostResult>> usual = _handlers.GetValueOrDefault(tool) ?? (static call => ValueTask.FromResult(Succeeded(call, "{}")));
        return On(tool, call => when is null || when(call) ? handler(call) : usual(call));
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    /// <summary>
    /// The tool host's internal <c>digest</c> over the workspace's files, as the real tool answers: each path's SHA-256,
    /// null for a path with no file (plan revisions 36 and 38).
    /// </summary>
    /// <summary>
    /// The repetition guard's identity of a file (plan revision 47, R10): the same while its content is the same, another
    /// once it changes, none for a path with no file.
    /// </summary>
    private ToolHostResult Identity(ScriptedCall call)
    {
        using JsonDocument arguments = JsonDocument.Parse(call.Call.ArgsCanonical);
        string path = arguments.RootElement.GetProperty("path").GetString()!;
        if (!WorkspacePath.TryParse(path, out _, out PathRefusal refusal))
        {
            // As the real handle does: a path the textual rules refuse is no file, and the read fails.
            return Failed(call, ErrorCodes.PathRefused, $"The path is refused: {refusal}.");
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("path", path);
            if (Files.TryGetValue(path, out string? content))
            {
                writer.WriteString("identity", $"0000000000000001:{Hex(DigestOf(path))[..32]}:{Encoding.UTF8.GetByteCount(content)}:{Hex(DigestOf(content))[..16]}:0");
            }
            else
            {
                writer.WriteNull("identity");
            }

            writer.WriteEndObject();
        }

        return Succeeded(call, Encoding.UTF8.GetString(buffer.ToArray()));
    }

    private ToolHostResult Digest(ScriptedCall call)
    {
        using JsonDocument arguments = JsonDocument.Parse(call.Call.ArgsCanonical);
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("files");
            foreach (string path in arguments.RootElement.GetProperty("paths").EnumerateArray().Select(static path => path.GetString()!))
            {
                writer.WriteStartObject();
                writer.WriteString("path", path);
                if (Files.TryGetValue(path, out string? content))
                {
                    writer.WriteString("sha256", Hex(DigestOf(content)));
                }
                else
                {
                    writer.WriteNull("sha256");
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Succeeded(call, Encoding.UTF8.GetString(buffer.ToArray()));
    }

    /// <summary>
    /// The tool host's internal <c>detect</c> over the workspace's files, as the real tool answers (plan revision 40,
    /// C1): the markers at the root, the script names of the root <c>package.json</c>, and the direct children of the
    /// root that hold <c>CMakeCache.txt</c>.
    /// </summary>
    private ToolHostResult Detect(ScriptedCall call)
    {
        string[] names = ["package.json", "Cargo.toml", "go.mod", "pyproject.toml", "pytest.ini", "setup.cfg", "CMakeLists.txt"];
        string[] extensions = [".sln", ".slnx", ".csproj"];
        string[] markers = [.. Files.Keys
            .Where(static path => !path.Contains('/', StringComparison.Ordinal))
            .Where(path => names.Contains(path, StringComparer.OrdinalIgnoreCase) || extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.Ordinal)];
        string[] scripts = [];
        if (Files.TryGetValue("package.json", out string? package))
        {
            using JsonDocument parsed = JsonDocument.Parse(package);
            scripts = parsed.RootElement.TryGetProperty("scripts", out JsonElement listed) && listed.ValueKind == JsonValueKind.Object
                ? [.. listed.EnumerateObject().Select(static script => script.Name)]
                : [];
        }

        string[] cmake = [.. Files.Keys
            .Where(static path => path.Split('/') is [_, "CMakeCache.txt"])
            .Select(static path => path.Split('/')[0])
            .Order(StringComparer.Ordinal)];
        VerifyFileData? verify = null;
        if (Files.TryGetValue(".ag1s/verify.json", out string? file))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(file);
            verify = bytes.Length > 64 * 1024
                ? new VerifyFileData(bytes.Length, null, null, "it is larger than 65536 bytes")
                : new VerifyFileData(bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)), file, null);
        }

        // The ignore rules' fingerprint, as the real tool host reports it (audit G1), stands for the ignore file alone
        // here: none without one, so that a workspace without it detects as it did before.
        string? ignore = Files.TryGetValue(".ag1s/ignore", out string? rules) ? "scripted-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rules))) : null;
        string data = JsonSerializer.Serialize(new DetectData(markers, scripts, cmake, verify, ignore), ScriptedJsonContext.Default.DetectData);
        return Succeeded(call, data);
    }

    private ToolHostResult Read(ScriptedCall call)
    {
        string path = call.Text("path")!;
        if (!Files.TryGetValue(path, out string? content))
        {
            return Failed(call, ErrorCodes.PathNotFound, $"'{path}' does not exist.");
        }

        string data = JsonSerializer.Serialize(new FileData(path, Hex(DigestOf(content)), content), ScriptedJsonContext.Default.FileData);
        return Succeeded(call, data);
    }

    /// <summary>The dry run and the change of <c>write</c>, with the same compare-and-swap the real tool makes.</summary>
    public async ValueTask<ToolHostResult> WriteAsync(ScriptedCall call)
    {
        string path = call.Text("path")!;
        string content = call.Text("content")!;
        string expected = call.Text("expectedSha256")!;
        Sha256Digest? before = Files.TryGetValue(path, out string? current) ? DigestOf(current) : null;
        if (!string.Equals(expected, before is { } found ? Hex(found) : "absent", StringComparison.Ordinal))
        {
            return Failed(call, ErrorCodes.PathCasMismatch, $"'{path}' is not in the state the call expects; nothing was changed.", new TargetChange(path, before, null));
        }

        byte[] diff = Encoding.UTF8.GetBytes($"--- {(current is null ? "/dev/null" : "a/" + path)}\n+++ b/{path}\n" + string.Concat(content.Split('\n').Select(static line => "+" + line + "\n")));
        await call.Output.WriteAsync(new ToolOutputChunk("diff", diff, Seq: 0), call.Cancellation);
        var target = new TargetChange(path, before, DigestOf(content));
        StreamSummary[] streams = [new StreamSummary("diff", diff.Length, new Sha256Digest(SHA256.HashData(diff)))];
        if (call.IsPreview)
        {
            return Succeeded(call, "{\"preview\":true}", EffectCertainty.None, target, streams);
        }

        if (current is not null)
        {
            // The file's bytes before it is replaced, as the real write sends them (PA-7; plan revision 50, U1).
            byte[] image = Encoding.UTF8.GetBytes(current);
            for (int start = 0, seq = 1; start < image.Length; start += ToolOutputChunk.MaxBytes, seq++)
            {
                await call.Output.WriteAsync(new ToolOutputChunk("before", image.AsMemory(start, Math.Min(ToolOutputChunk.MaxBytes, image.Length - start)), Seq: seq), call.Cancellation);
            }

            streams = [.. streams, new StreamSummary("before", image.Length, new Sha256Digest(SHA256.HashData(image)))];
        }

        Files[path] = content;
        return Succeeded(call, "{\"preview\":false}", EffectCertainty.Committed, target, streams);
    }

    /// <summary>The order of UTF-8 byte strings.</summary>
    private sealed class Utf8 : IComparer<byte[]>
    {
        public static readonly Utf8 Order = new();

        public int Compare(byte[]? x, byte[]? y) => x.AsSpan().SequenceCompareTo(y);
    }
}
