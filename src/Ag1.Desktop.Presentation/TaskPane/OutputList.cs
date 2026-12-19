using System.Collections.ObjectModel;
using System.Globalization;
using System.Threading.Channels;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// The session panel's Outputs (row D-P8-118, plan revision 193): what the session produced, as the Host's <c>outputs.read</c> gives it from
/// the journal, newest first, read again whenever the session's stream records a call's end or an answer, so it follows a turn as it runs
/// and is the same after a restart. The first <see cref="FirstShown"/> rows show; Show more opens the rest in place.
/// </summary>
public sealed partial class OutputList : ObservableObject
{
    /// <summary>How many rows show before Show more.</summary>
    public const int FirstShown = 6;

    private static readonly string[] Rereads = [EventTypes.OpSucceeded, EventTypes.OpFailed, EventTypes.OpEffectResolved, EventTypes.TurnModelResponded, EventTypes.TurnEnded];

    private readonly Func<OutputsReadBody, CancellationToken, Task<OutputsBody>> _read;
    private readonly Func<OutputOpenBody, CancellationToken, Task<OutputOpenResultBody>> _open;
    private readonly IUiDispatcher _ui;
    private readonly SessionId _sessionId;
    private readonly string _stream;
    private readonly Channel<bool> _rereads = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private IReadOnlyList<OutputRow> _all = [];
    private bool _expanded;

    public OutputList(HostConnection connection, IUiDispatcher ui, SessionId sessionId)
        : this(
            (body, token) => connection.CallAsync<OutputsReadBody, OutputsBody>(OutputMethods.Read, body, token),
            (body, token) => connection.CallAsync<OutputOpenBody, OutputOpenResultBody>(OutputMethods.Open, body, token),
            ui,
            sessionId)
    {
        Images = new ImageReader(connection, sessionId);
    }

    /// <summary>For the tests: the Host's two methods as functions.</summary>
    internal OutputList(Func<OutputsReadBody, CancellationToken, Task<OutputsBody>> read, Func<OutputOpenBody, CancellationToken, Task<OutputOpenResultBody>> open, IUiDispatcher ui, SessionId sessionId)
    {
        _read = read;
        _open = open;
        _ui = ui;
        _sessionId = sessionId;
        _stream = StreamId.ForSession(sessionId).ToString();
    }

    /// <summary>How a kept picture's pixels are read; null where none is reachable.</summary>
    public ImageReader? Images { get; }

    /// <summary>The rows shown: the first <see cref="FirstShown"/>, or all once Show more was pressed.</summary>
    public ObservableCollection<OutputRow> Rows { get; } = [];

    /// <summary>Whether the session produced anything, so that the section shows.</summary>
    [ObservableProperty]
    public partial bool HasOutputs { get; private set; }

    /// <summary>Whether there are more rows than <see cref="FirstShown"/>, so that Show more (or Show less) is offered.</summary>
    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    /// <summary>The words of the button under the list.</summary>
    [ObservableProperty]
    public partial string MoreLabel { get; private set; } = "Show more";

    /// <summary>The section's name for a screen reader: "Outputs" and how many.</summary>
    [ObservableProperty]
    public partial string AccessibleName { get; private set; } = "Outputs";

    /// <summary>One quiet line under the list, such as why a file did not open; empty when there is nothing to say.</summary>
    [ObservableProperty]
    public partial string Note { get; private set; } = string.Empty;

    /// <summary>Whether a journal event of the session changes what <c>outputs.read</c> says.</summary>
    public static bool IsOutputEvent(string type) => Rereads.Contains(type, StringComparer.Ordinal);

    /// <summary>One event of the subscription; called on the connection's reading thread.</summary>
    public void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if ((string.Equals(envelope.Method, UiMethods.JournalEvent, StringComparison.Ordinal)
                && IpcBody.Decode<JournalEventBody>(envelope.Body) is { } stored
                && string.Equals(stored.Stream, _stream, StringComparison.Ordinal)
                && IsOutputEvent(stored.Type))
            || string.Equals(envelope.Method, UiMethods.Resync, StringComparison.Ordinal))
        {
            _rereads.Writer.TryWrite(true);
        }
    }

    /// <summary>Reads the outputs now and again after each event that changes them, until <paramref name="cancellationToken"/> ends.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        _rereads.Writer.TryWrite(true);
        try
        {
            while (await _rereads.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                _rereads.Reader.TryRead(out _);
                try
                {
                    await ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (HostCallException)
                {
                    // A Host without outputs, or one that refused this read: what shows stays, and the next change reads again.
                }
            }
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The connection ended or the session closed.
        }
    }

    /// <summary>Reads the outputs from the Host.</summary>
    public async Task ReadAsync(CancellationToken cancellationToken)
    {
        OutputsBody outputs = await _read(new OutputsReadBody(_sessionId), cancellationToken).ConfigureAwait(false);
        _ui.Post(() => Show(outputs));
    }

    /// <summary>Shows what <c>outputs.read</c> gave; called on the UI thread.</summary>
    public void Show(OutputsBody outputs)
    {
        ArgumentNullException.ThrowIfNull(outputs);
        HashSet<string> repeated = [.. outputs.Outputs
            .Where(static output => string.Equals(output.Kind, OutputKinds.File, StringComparison.Ordinal))
            .GroupBy(static output => output.Name, StringComparer.OrdinalIgnoreCase)
            .Where(static names => names.Count() > 1)
            .Select(static names => names.Key)];
        _all = [.. outputs.Outputs.Select(output => new OutputRow(output, repeated.Contains(output.Name) ? FolderOf(output.Path) : string.Empty))];
        int total = _all.Count + (outputs.More ?? 0);
        AccessibleName = "Outputs, " + total.ToString(CultureInfo.CurrentCulture) + (total == 1 ? " item" : " items");
        Fill();
    }

    /// <summary>Show more: the rest open in place; pressed again, the first rows alone.</summary>
    public void ToggleMore()
    {
        _expanded = !_expanded;
        Fill();
    }

    /// <summary>Opens a file of the outputs in the preview pane; what kept it from opening is said in <see cref="Note"/>.</summary>
    public async Task<bool> OpenAsync(OutputRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Body.Path is not { } path)
        {
            return false;
        }

        string said;
        bool shown = false;
        try
        {
            OutputOpenResultBody opened = await _open(new OutputOpenBody(_sessionId, path), cancellationToken).ConfigureAwait(false);
            shown = opened.Opened;
            said = shown ? string.Empty : opened.Problem ?? "The file was not opened.";
        }
        catch (HostCallException refused)
        {
            said = HostRefusals.Words(refused, "The file was not opened.");
        }

        _ui.Post(() => Note = said);
        return shown;
    }

    /// <summary>The SVG text of a drawing an answer gave; null when the Host no longer gives it.</summary>
    public async Task<string?> DrawingAsync(OutputRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        OutputsBody read = await _read(new OutputsReadBody(_sessionId, row.Body.Id), cancellationToken).ConfigureAwait(false);
        return read.Outputs.FirstOrDefault(output => string.Equals(output.Id, row.Body.Id, StringComparison.Ordinal))?.Svg;
    }

    /// <summary>Says <paramref name="words"/> in the quiet line under the list; called on the UI thread.</summary>
    public void Say(string words) => Note = words;

    private void Fill()
    {
        List<OutputRow> shown = [.. _expanded ? _all : _all.Take(FirstShown)];

        // The same rows are left as they are, so a read that changed nothing never moves the keyboard's place in the list.
        if (!Rows.SequenceEqual(shown))
        {
            Rows.Clear();
            foreach (OutputRow row in shown)
            {
                Rows.Add(row);
            }
        }

        HasOutputs = _all.Count > 0;
        HasMore = _all.Count > FirstShown;
        MoreLabel = _expanded ? "Show less" : "Show more";
    }

    private static string FolderOf(string? path)
    {
        if (path is null)
        {
            return string.Empty;
        }

        int slash = path.LastIndexOf('/');
        return slash > 0 ? path[..slash] : "this folder";
    }
}
