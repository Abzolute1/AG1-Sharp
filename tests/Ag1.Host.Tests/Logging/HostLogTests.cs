using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Tools;
using Ag1.Domain.Errors;
using Ag1.Domain.Secrets;
using Ag1.Host.Egress;
using Ag1.Host.Logging;
using Ag1.Host.Pipes;
using Ag1.Host.Tests.Support;
using Ag1.Security.Windows.Ipc;
using Ag1.Security.Windows.Tests.Support;
using Ag1.Testing.Manifest;
using Ag1.Tools.Catalog;

namespace Ag1.Host.Tests.Logging;

/// <summary>
/// The Host's log (audit 2026-12-02, P4) and the robustness of its connections (P6): every line passes the redactor, no line can be
/// split by what it carries, the files roll and stay few, a start that fails says why, and a connection that meets a defect gives
/// back its slot and never keeps the Host from closing its journal.
/// </summary>
public sealed class HostLogTests : IDisposable
{
    private const string Secret = "sk-test-0123456789abcdef-never-in-a-log";

    private readonly string _folder = TestManifest.CreateFolder("ag1s-log-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => TestManifest.DeleteFolder(_folder);

    [Fact]
    public void A_secret_written_into_every_field_never_reaches_the_file()
    {
        var redactor = new Redactor();
        using (var value = new SecretValue(Secret))
        {
            Assert.True(redactor.Tell(value));
        }

        string logs = Path.Combine(_folder, "logs");
        using (HostLog log = HostLog.Open(logs, redactor, TimeProvider.System))
        {
            Exception inner = new IOException("inner " + Secret);
            var outer = new Ag1Exception(ErrorCodes.HostDefect, "outer " + Secret, inner);
            log.Info("area " + Secret, "message " + Secret);
            log.Warn("area " + Secret, "message " + Secret, new InvalidOperationException("warned " + Secret));
            log.Error("area " + Secret, "message " + Secret, Thrown(outer));
        }

        string written = File.ReadAllText(Path.Combine(logs, HostEnvironment.LogFileName));
        Assert.DoesNotContain(Secret, written, StringComparison.Ordinal);
        Assert.DoesNotContain("0123456789abcdef", written, StringComparison.Ordinal);
        Assert.Contains(Redactor.Mark, written, StringComparison.Ordinal);
        Assert.Contains("Ag1.Domain.Errors.Ag1Exception", written, StringComparison.Ordinal);
        Assert.Contains("caused by System.IO.IOException", written, StringComparison.Ordinal);
        Assert.Contains("[" + ErrorCodes.HostDefect.Value + "]", written, StringComparison.Ordinal);
        Assert.Contains("    at ", written, StringComparison.Ordinal);
    }

    [Fact]
    public void What_a_line_carries_cannot_make_a_line_of_its_own()
    {
        string logs = Path.Combine(_folder, "logs");
        using (HostLog log = HostLog.Open(logs, new Redactor(), TimeProvider.System))
        {
            log.Info("pipe", "first\n2026-01-01T00:00:00.000Z ERROR forged: second\r\nthird");
        }

        string[] lines = File.ReadAllLines(Path.Combine(logs, HostEnvironment.LogFileName));
        Assert.Single(lines);
        Assert.Contains("forged", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void The_log_rolls_over_at_its_size_and_keeps_three_older_files()
    {
        string logs = Path.Combine(_folder, "logs");
        const long Cap = 2_048;
        using (HostLog log = HostLog.Open(logs, new Redactor(), TimeProvider.System, Cap))
        {
            for (int line = 0; line < 400; line++)
            {
                log.Info("test", $"line {line} of the rolling test, long enough to fill a file in a few dozen lines");
            }
        }

        string[] files = [.. Directory.GetFiles(logs).Select(Path.GetFileName).Order(StringComparer.Ordinal)!];
        Assert.Equal(["host.1.log", "host.2.log", "host.3.log", "host.log"], files);
        Assert.All(Directory.GetFiles(logs), static file => Assert.InRange(new FileInfo(file).Length, 1, Cap));
        Assert.Contains("line 399 ", File.ReadAllText(Path.Combine(logs, "host.log")), StringComparison.Ordinal);
    }

    [Fact]
    public void A_start_error_is_written_redacted_and_cleared_by_the_next_start()
    {
        var redactor = new Redactor();
        using (var value = new SecretValue(Secret))
        {
            redactor.Tell(value);
        }

        StartError.Write(_folder, "AG1-JRN-001: locked; key " + Secret, redactor, TimeProvider.System);
        string path = Path.Combine(HostEnvironment.LogDirectory(_folder), HostEnvironment.StartErrorFileName);
        string text = File.ReadAllText(path);

        Assert.StartsWith("AG1-JRN-001: locked; key " + Redactor.Mark, text, StringComparison.Ordinal);
        StartError.Clear(_folder);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task A_Host_logs_its_start_and_its_stop_and_answers_where_its_log_is()
    {
        string logs;
        string defectFile;
        await using (HostBench bench = await HostBench.StartAsync())
        {
            logs = HostEnvironment.LogDirectory(bench.Options.DataDirectory);
            StartError.Write(bench.Options.DataDirectory, "left over", new Redactor(), TimeProvider.System);
            await bench.RestartAsync();
            TestClient client = await bench.ConnectAsync(IpcProtocol.AutomationRole);

            HostLogsBody answer = await client.CallAsync<EmptyBody, HostLogsBody>(UiMethods.HostLogs, new EmptyBody());

            Assert.Equal(logs, answer.Folder);
            Assert.False(File.Exists(Path.Combine(logs, HostEnvironment.StartErrorFileName)));
            await bench.StopAsync();
            defectFile = Path.Combine(logs, HostEnvironment.LogFileName);
            string written = await File.ReadAllTextAsync(defectFile, Ct);
            Assert.Contains("start: the journal opened in ", written, StringComparison.Ordinal);
            Assert.Contains("start: serving the pipe after ", written, StringComparison.Ordinal);
            Assert.Contains("connected as automation", written, StringComparison.Ordinal);
            Assert.Contains("stop: the Host stopped and closed its journal", written, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 2026-12-11: a Host that upgraded the journal's schema (16 to 17) left no line about it in its log, though the copy it took first is
    /// the only way back to the build before. Now the open that upgrades says from which version to which, and where the copy is; an
    /// open that upgrades nothing says nothing of it.
    /// </summary>
    [Fact]
    public async Task A_Host_that_upgrades_the_journal_logs_the_versions_and_the_copy_once_and_only_then()
    {
        await using HostBench bench = await HostBench.StartAsync();
        var paths = new Ag1.Journal.JournalPaths(bench.Options.JournalDirectory);
        string log = Path.Combine(HostEnvironment.LogDirectory(bench.Options.DataDirectory), HostEnvironment.LogFileName);

        long current = 0;
        await bench.RestartAsync(() => current = StampVersionSixteen(paths.Database));
        Assert.True(current >= 19);
        string copy = Assert.Single(Directory.GetFiles(paths.Backups));
        await bench.RestartAsync();
        await bench.StopAsync();

        string[] lines = [.. (await File.ReadAllLinesAsync(log, Ct)).Where(line => line.Contains("schema was upgraded", StringComparison.Ordinal))];
        string line = Assert.Single(lines);
        Assert.Contains("INFO ", line, StringComparison.Ordinal);
        string expected = string.Create(CultureInfo.InvariantCulture, $"start: the journal's schema was upgraded from version 16 to {current}; the file as it was is copied to {copy}");
        Assert.EndsWith(expected, line, StringComparison.Ordinal);
    }

    /// <summary>Stamps the journal as a build of version 16 wrote it; version 17 changed no table, so the stamp is all.</summary>
    private static long StampVersionSixteen(string database)
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        connection.Open();
        using var read = new Microsoft.Data.Sqlite.SqliteCommand("PRAGMA user_version;", connection);
        long current = Assert.IsType<long>(read.ExecuteScalar());
        using var command = new Microsoft.Data.Sqlite.SqliteCommand("PRAGMA user_version = 16; UPDATE meta SET value = '16' WHERE key = 'schema_version';", connection);
        command.ExecuteNonQuery();
        return current;
    }

    [Fact]
    public async Task A_Host_that_refuses_before_its_data_directory_exists_creates_nothing_and_one_that_fails_later_logs_why()
    {
        string container = TestManifest.CreateFolder("ag1s-nostart-");
        try
        {
            var options = new HostOptions(Path.Combine(container, "data"), $"ag1s-test-nostart-{Environment.ProcessId}", AppContext.BaseDirectory, Path.Combine(container, "no-contained"), Offline: true, "test-host") { Containers = Ag1.Testing.Containment.NoContainers.Instance };

            await Assert.ThrowsAsync<Ag1Exception>(() => HostRuntime.StartAsync(options, new FixedVerifier(), TimeProvider.System, Ct));

            Assert.False(Directory.Exists(options.DataDirectory));
        }
        finally
        {
            TestManifest.DeleteFolder(container);
        }

        // A second Host on a data directory one already holds fails once it has begun: that is written down.
        await using HostBench bench = await HostBench.StartAsync();
        Exception refused = await Assert.ThrowsAnyAsync<Exception>(() => HostRuntime.StartAsync(bench.Options, new FixedVerifier(), TimeProvider.System, Ct));
        // The running Host writes the same file: it is read as the CLI reads it, sharing it.
        await using var shared = new FileStream(Path.Combine(HostEnvironment.LogDirectory(bench.Options.DataDirectory), HostEnvironment.LogFileName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(shared);
        string written = await reader.ReadToEndAsync(Ct);
        Assert.Contains("ERROR start: the Host did not start", written, StringComparison.Ordinal);
        Assert.Contains(refused.GetType().FullName!, written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_data_folder_too_deep_for_the_sandbox_s_temporary_folder_is_refused_in_one_sentence_before_anything_is_created()
    {
        // The second live campaign of 2026-12-04 (D-P8-84): past 260 characters for a contained TEMP every Windows PowerShell command hung.
        string container = TestManifest.CreateFolder("ag1s-deep-");
        try
        {
            string data = Path.Combine(container, new string('d', Ag1.Security.Windows.Launching.SandboxTemp.MaxDataChars - container.Length));
            var options = new HostOptions(data, $"ag1s-test-deep-{Environment.ProcessId}", AppContext.BaseDirectory, Path.Combine(container, "no-contained"), Offline: true, "test-host") { Containers = Ag1.Testing.Containment.NoContainers.Instance };

            Ag1Exception refused = await Assert.ThrowsAsync<Ag1Exception>(() => HostRuntime.StartAsync(options, new FixedVerifier(), TimeProvider.System, Ct));

            Assert.Equal(ErrorCodes.ContainmentSetupFailed, refused.Code);
            Assert.Equal($"The data folder's path has {data.Length} characters and programs in the sandbox stop working when it has more than {Ag1.Security.Windows.Launching.SandboxTemp.MaxDataChars}, so choose a data folder with a shorter path.", refused.Message);
            Assert.False(Directory.Exists(data));
        }
        finally
        {
            TestManifest.DeleteFolder(container);
        }
    }

    [Fact]
    public async Task A_request_that_meets_a_defect_is_logged_with_its_stack_and_the_Host_still_closes_its_journal()
    {
        // A defect in the Host (audit P6): the answering task used to rethrow, so the connection's close threw, its slot was kept,
        // and stopping the Host threw before the journal closed.
        var composition = new HostComposition(new DefectiveCatalog(ToolCatalog.CreateDefault()), Path.Combine(ProbeToolchain.Directory, "ag1s-toolhost.exe"), new SystemResolver(), new TlsConnector());
        HostBench bench = await HostBench.StartAsync(composition: composition);
        string log = Path.Combine(HostEnvironment.LogDirectory(bench.Options.DataDirectory), HostEnvironment.LogFileName);
        try
        {
            await using (TestClient owner = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.OwnerRole))
            {
                WorkspaceInfoBody workspace = await owner.GrantAsync(bench.NewDirectory());
                HostCallException failed = await Assert.ThrowsAsync<HostCallException>(() => owner.CreateSessionAsync(workspace.WorkspaceId, HostBench.Script()));
                Assert.Equal(ErrorCodes.HostDefect.Value, failed.Code);
            }

            await bench.StopAsync();
            string written = await File.ReadAllTextAsync(log, Ct);
            Assert.Matches("request \\d+ session\\.create failed: " + ErrorCodes.HostDefect.Value + " \\| System\\.InvalidOperationException", written);
            Assert.Contains("    at ", written, StringComparison.Ordinal);
            Assert.Contains("stop: the Host stopped and closed its journal", written, StringComparison.Ordinal);
        }
        finally
        {
            await bench.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_connection_whose_handshake_meets_a_defect_gives_its_slot_back()
    {
        // 70 connections whose role decision throws, more than the 64 slots; then one that is decided. Before P6 every failed
        // connection kept its slot for good, and the last one was turned away.
        var verifier = new FailingVerifier(failures: 70);
        await using HostBench bench = await HostBench.StartAsync(verifier);
        for (int attempt = 0; attempt < 70; attempt++)
        {
            await Assert.ThrowsAnyAsync<Exception>(() => TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole));
        }

        await using TestClient client = await TestClient.ConnectAsync(bench.Options.PipeName, IpcProtocol.AutomationRole);
        Assert.Equal(IpcProtocol.AutomationRole, (await client.StatusAsync()).Role);
    }

    private static Ag1Exception Thrown(Ag1Exception error)
    {
        try
        {
            throw error;
        }
        catch (Ag1Exception caught)
        {
            return caught;
        }
    }

    /// <summary>Decides nothing for its first <c>failures</c> clients: the decision throws, as a defect in the verifier would.</summary>
    private sealed class FailingVerifier(int failures) : IClientVerifier
    {
        private int _left = failures;

        public RoleDecision Decide(string requestedRole, ConnectedClient? client) =>
            Interlocked.Decrement(ref _left) >= 0 ? throw new InvalidOperationException("a planted defect in the role decision") : new RoleDecision(requestedRole, null);
    }

    /// <summary>The default catalog, but its catalog for a workspace throws, as a defect in the Host would.</summary>
    private sealed class DefectiveCatalog(IToolCatalog inner) : IToolCatalog
    {
        public IReadOnlyList<ToolCatalogEntry> Entries => inner.Entries;

        public IToolCatalog ForWorkspace(string workspaceRoot) => throw new InvalidOperationException("a planted defect for " + Secret);

        public bool TryPrepare(string tool, JsonElement arguments, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out PreparedToolCall? call, [System.Diagnostics.CodeAnalysis.NotNullWhen(false)] out ToolFailure? failure) =>
            inner.TryPrepare(tool, arguments, out call, out failure);

        public Ag1.Domain.Primitives.Sha256Digest? CommandDigest(PreparedToolCall call, Ag1.Domain.Tools.ToolHostEnvironment environment) => inner.CommandDigest(call, environment);

        public IReadOnlyList<Ag1.Domain.Authority.ApprovalField> Describe(PreparedToolCall call, Ag1.Domain.Tools.ToolHostEnvironment environment, string? preview) => inner.Describe(call, environment, preview);

        public string Render(ToolReceipt receipt, Ag1.Domain.Primitives.Sha256Digest resultDigest) => inner.Render(receipt, resultDigest);

        public ResultSource? SourceOf(ToolReceipt receipt) => inner.SourceOf(receipt);

        public IReadOnlyList<WebPageSource> WebSourcesOf(ToolReceipt receipt) => inner.WebSourcesOf(receipt);

        public ToolLevel? LevelOf(ToolReceipt receipt) => inner.LevelOf(receipt);
    }
}
