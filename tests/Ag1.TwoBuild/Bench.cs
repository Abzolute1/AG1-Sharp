using System.Globalization;
using System.Runtime.CompilerServices;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Domain.Ports;
using Ag1.Domain.Providers;
using Ag1.Journal;
using Ag1.Kernel;
using Ag1.Kernel.Context.Compiler;
#if LATER_BUILD
using Ag1.Kernel.Tests.Support;
#endif
using Ag1.Testing;
using Ag1.Testing.Approvals;
using Ag1.Testing.Models;
using Ag1.Testing.Tools;
using Ag1.Tools.Catalog;

namespace Ag1.TwoBuild;

/// <summary>
/// A kernel on the journal in a directory, with a scripted model, scripted tools and an approver who approves. A request that asks
/// for a summary, offering <c>submit_summary</c> alone, is answered with one, outside the script (audit 2026-12-02, V2); every other
/// request is the script's and is noted as sent. A directory that holds a <c>window.txt</c> is opened under that window.
/// </summary>
internal sealed class Bench : IAsyncDisposable, IModelProvider<ModelRequest, ModelEvent>
{
    private readonly JournalWriter _writer;
    private readonly JournalReader _reader;

    private Bench(JournalWriter writer, string journal, FakeModelProvider model, SequentialIdSource ids, int window)
    {
        _writer = writer;
        _reader = SqliteJournal.OpenReader(journal);
        Model = model;
        Ids = ids;
        Options = new KernelOptions(Harness.BoundaryKey) { Context = new CompilerOptions(window) };
        ScriptedToolHost tools = Tools();
#if LATER_BUILD
        IToolCatalog catalog = new MutatedCatalog(ToolCatalog.CreateDefault());
#else
        IToolCatalog catalog = ToolCatalog.CreateDefault();
#endif
        Ports = new KernelPorts(writer, _reader, writer.Blobs, tools, this, catalog, TestClock.Create(), ids);
    }

    public FakeModelProvider Model { get; }

    public SequentialIdSource Ids { get; }

    public KernelPorts Ports { get; }

    public KernelOptions Options { get; }

    public ScriptedApprovalPresenter Presenter { get; } = new ScriptedApprovalPresenter().Approve();

    /// <summary>How many summaries were asked for.</summary>
    public int Summaries { get; private set; }

    public static async Task<Bench> OpenAsync(string directory, params IReadOnlyList<ModelEvent>[] responses)
    {
        string journal = Path.Combine(directory, "journal");
        string counter = Path.Combine(directory, "processes.txt");
        long process = File.Exists(counter) ? long.Parse(await File.ReadAllTextAsync(counter).ConfigureAwait(false), CultureInfo.InvariantCulture) + 1 : 1;
        await File.WriteAllTextAsync(counter, process.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        string noted = Path.Combine(directory, "window.txt");
        int window = File.Exists(noted) ? int.Parse(await File.ReadAllTextAsync(noted).ConfigureAwait(false), CultureInfo.InvariantCulture) : Harness.Window;
        var ids = new SequentialIdSource(process * Harness.IdsPerProcess);
        JournalWriter writer = await SqliteJournal.OpenWriterAsync(journal, new JournalOptions(Environment.ProcessId, Harness.Build), TestClock.Create(), ids, CancellationToken.None).ConfigureAwait(false);
        return new Bench(writer, journal, FakeModelProvider.Answering(responses), ids, window);
    }

    public async IAsyncEnumerable<ModelEvent> StreamAsync(ModelRequest request, ProviderProfile profile, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (request.Tools is [{ Name: "submit_summary" }])
        {
            Summaries++;
            foreach (ModelEvent one in ModelScript.Call(("s" + Summaries.ToString(CultureInfo.InvariantCulture), "submit_summary", """{"objective":"Read the big files.","currentState":"Reading.","nextSteps":[],"failedApproaches":[],"decisions":["Read them one by one."],"openItems":[],"fileRefs":[],"evidenceRefs":[]}""")))
            {
                yield return one;
            }

            yield break;
        }

        await foreach (ModelEvent one in Model.StreamAsync(request, profile, cancellationToken).ConfigureAwait(false))
        {
            yield return one;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _reader.DisposeAsync().ConfigureAwait(false);
        await _writer.DisposeAsync().ConfigureAwait(false);
    }

    private static ScriptedToolHost Tools()
    {
        var tools = new ScriptedToolHost();
        for (int file = 1; file <= 40; file++)
        {
            tools.Files[string.Create(CultureInfo.InvariantCulture, $"f{file}.txt")] =
                string.Concat(Enumerable.Range(0, 40).Select(line => string.Create(CultureInfo.InvariantCulture, $"file {file} line {line}: text of an ordinary length, read by a tool\n")));
        }

        // The compacting session's reads, each just under a quarter of its target.
        for (int file = 1; file <= 4; file++)
        {
            tools.Files[string.Create(CultureInfo.InvariantCulture, $"big{file}.txt")] = new string((char)('a' + file), Harness.CompactingRead) + "\n";
        }

        // A search that finds lines a stub keeps as salient.
        tools.On("grep", static call =>
        {
            string pattern = call.Text("pattern")!;
            string matches = string.Join(',', Enumerable.Range(1, 24).Select(line => $$"""{"file":"src/{{pattern}}.cs","line":{{line}},"text":"error in {{pattern}} at step {{line}}: the value was not what the caller expected"}"""));
            return ValueTask.FromResult(ScriptedToolHost.Succeeded(call, $$"""{"matches":[{{matches}}],"filesSearched":12,"filesSkipped":0,"truncated":false}"""));
        });
        return tools;
    }
}
