using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.TaskPane;

/// <summary>
/// One recorded event as the Advanced tab shows it (plan revision 81, design notes C26): read again from
/// the Host when the user chooses it in History, with its payload as indented JSON in which every control and format character
/// is written as its escape. It keeps nothing but the event on screen.
/// </summary>
public sealed partial class EventInspector : ObservableObject
{
    /// <summary>A payload longer than this many characters is cut.</summary>
    public const int MaxPayloadLength = 65_536;

    // The text goes to a text block, never into HTML, so the relaxed encoder's letters and symbols stay as they are; the
    // control and format characters are escaped after it, whatever it left.
    private static readonly JsonWriterOptions Indented = new() { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;
    private long _asked;

    public EventInspector(HostConnection connection, IUiDispatcher ui)
    {
        _connection = connection;
        _ui = ui;
    }

    /// <summary>The event's type, as the journal names it; empty until one is chosen.</summary>
    [ObservableProperty]
    public partial string Type { get; private set; } = string.Empty;

    /// <summary>Its recorded facts, one per line: sequence, stream, schema version and time.</summary>
    [ObservableProperty]
    public partial string Facts { get; private set; } = string.Empty;

    /// <summary>Its payload as indented JSON, escaped and possibly cut.</summary>
    [ObservableProperty]
    public partial string Payload { get; private set; } = string.Empty;

    /// <summary>Said under a payload that was cut; empty otherwise.</summary>
    [ObservableProperty]
    public partial string CutNote { get; private set; } = string.Empty;

    /// <summary>Why the event could not be read; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = string.Empty;

    /// <summary>Whether an event is shown.</summary>
    public bool HasEvent => Type.Length > 0;

    /// <summary>Whether nothing is chosen yet.</summary>
    public bool IsEmpty => Type.Length == 0 && Problem.Length == 0;

    /// <summary>Whether the payload was cut.</summary>
    public bool IsCut => CutNote.Length > 0;

    /// <summary>Whether the read failed.</summary>
    public bool HasProblem => Problem.Length > 0;

    /// <summary>Reads the event at <paramref name="seq"/> from the Host and shows it; the latest choice wins.</summary>
    public async Task ShowAsync(long seq, CancellationToken cancellationToken)
    {
        _asked = seq;
        try
        {
            JournalReadResultBody read = await _connection.CallAsync<JournalReadBody, JournalReadResultBody>(UiMethods.JournalRead, new JournalReadBody(seq, 1), cancellationToken).ConfigureAwait(false);
            JournalEventBody? stored = read.Events.FirstOrDefault(one => one.Seq == seq);
            _ui.Post(() =>
            {
                if (_asked == seq)
                {
                    Show(stored, stored is null ? string.Create(CultureInfo.CurrentCulture, $"The journal has no event {seq:N0}.") : string.Empty);
                }
            });
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            _ui.Post(() =>
            {
                if (_asked == seq)
                {
                    Show(null, "The background service could not read the event: " + failed.Message);
                }
            });
        }
    }

    /// <summary>
    /// A payload as indented JSON in which every control character but a line feed and every format character (a right-to-left
    /// override, a zero-width joiner) is written as its <c>\uXXXX</c> escape: the JSON stays valid, and hostile text shows for
    /// what it is. Cut at <see cref="MaxPayloadLength"/>; the flag says whether it was.
    /// </summary>
    public static (string Text, bool Cut) Format(JsonElement payload)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer, Indented))
        {
            payload.WriteTo(writer);
        }

        string indented = Encoding.UTF8.GetString(buffer.WrittenSpan);
        var shown = new StringBuilder(indented.Length);
        foreach (char c in indented)
        {
            UnicodeCategory category = char.GetUnicodeCategory(c);
            if ((category == UnicodeCategory.Control && c != '\n') || category == UnicodeCategory.Format)
            {
                shown.Append(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}");
            }
            else
            {
                shown.Append(c);
            }
        }

        if (shown.Length <= MaxPayloadLength)
        {
            return (shown.ToString(), false);
        }

        // The encoder writes a character outside the basic plane as its two escapes, so no cut falls between the halves of a pair.
        return (shown.ToString(0, MaxPayloadLength), true);
    }

    private void Show(JournalEventBody? stored, string problem)
    {
        Problem = problem;
        if (stored is null)
        {
            Type = string.Empty;
            Facts = string.Empty;
            Payload = string.Empty;
            CutNote = string.Empty;
        }
        else
        {
            (string text, bool cut) = Format(stored.Payload);
            Type = stored.Type;
            Facts = string.Join('\n', new[]
            {
                string.Create(CultureInfo.CurrentCulture, $"Sequence {stored.Seq:N0}"),
                string.Create(CultureInfo.CurrentCulture, $"Stream {stored.Stream}, at {stored.StreamSeq:N0}"),
                string.Create(CultureInfo.CurrentCulture, $"Schema version {stored.SchemaVersion}"),
                "Recorded " + stored.OccurredUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture),
            });
            Payload = text;
            CutNote = cut ? string.Create(CultureInfo.CurrentCulture, $"The payload is longer than {MaxPayloadLength:N0} characters; only its start is shown.") : string.Empty;
        }

        OnPropertyChanged(nameof(HasEvent));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(IsCut));
        OnPropertyChanged(nameof(HasProblem));
    }
}
