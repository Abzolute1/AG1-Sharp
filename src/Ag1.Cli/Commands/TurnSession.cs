using System.Text;
using Ag1.Cli.Approvals;
using Ag1.Cli.Hosting;
using Ag1.Cli.Terminal;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Cli.Commands;

/// <summary>
/// One session as the command line shows it: a prompt goes to the Host, and while the turn runs the model's
/// text, each tool call and each request for approval appear as they arrive. Everything that came from the
/// model or a tool is printed through <see cref="Sanitizer"/>; the approval prompt is the only thing that ever
/// uses the alternate screen.
/// </summary>
internal sealed class TurnSession
{
    private const string Dim = "\x1b[2m";
    private const string Reset = "\x1b[0m";

    private readonly CliContext _context;
    private readonly HostLink _link;
    private readonly SessionId _session;
    private readonly string _stream;
    private readonly Approver _approver;
    private string _answer = string.Empty;
    private string _said = string.Empty;
    private bool _lineOpen;
    private TurnId _finished;

    public TurnSession(CliContext context, HostLink link, SessionId session, ApprovalScript? script)
    {
        _context = context;
        _link = link;
        _session = session;
        _stream = StreamId.ForSession(session).ToString();
        _approver = new Approver(context, link, script);
    }

    /// <summary>The connection to the Host.</summary>
    public HostLink Link => _link;

    /// <summary>Runs one turn and returns how it ended. Cancelling asks the Host to cancel the turn and waits for it to end.</summary>
    public Task<TurnResultBody> PromptAsync(string prompt, CancellationToken cancellationToken) =>
        RunAsync(() => _link.CallAsync<PromptSendBody, TurnResultBody>(UiMethods.PromptSend, new PromptSendBody(_session, prompt), cancellationToken));

    /// <summary>Runs the turn that starts a goal (plan revision 43, G2), shown as a prompt's turn is.</summary>
    public Task<TurnResultBody> StartGoalAsync(GoalStartBody start, CancellationToken cancellationToken) =>
        RunAsync(() => _link.CallAsync<GoalStartBody, TurnResultBody>(UiMethods.GoalStart, start, cancellationToken));

    private async Task<TurnResultBody> RunAsync(Func<Task<TurnResultBody>> call)
    {
        _answer = string.Empty;
        _said = string.Empty;
        Task<TurnResultBody> turn = call();
        while (!turn.IsCompleted)
        {
            Task<bool> arrived = _link.Events.WaitToReadAsync(CancellationToken.None).AsTask();
            await Task.WhenAny(turn, arrived).ConfigureAwait(false);
            await DrainAsync().ConfigureAwait(false);
        }

        TurnResultBody result = await turn.ConfigureAwait(false);
        await DrainAsync().ConfigureAwait(false);
        Finish(result);
        return result;
    }

    private async Task DrainAsync()
    {
        while (_link.Events.TryRead(out Envelope? envelope))
        {
            await ShowAsync(envelope).ConfigureAwait(false);
        }
    }

    private async Task ShowAsync(Envelope envelope)
    {
        switch (envelope.Method)
        {
            case UiMethods.TurnText when IpcBody.Decode<TurnTextBody>(envelope.Body) is { } text && text.SessionId == _session && text.TurnId != _finished:
                _answer += text.Text;
                _said += text.Text;
                Say(text.Text);
                break;
            case UiMethods.TurnRetry when IpcBody.Decode<TurnRetryBody>(envelope.Body) is { } retry && retry.SessionId == _session && retry.TurnId != _finished:
                Withdraw();
                break;
            case UiMethods.TurnTool when IpcBody.Decode<TurnToolBody>(envelope.Body) is { } tool && tool.SessionId == _session && tool.TurnId != _finished:
                ShowTool(tool);
                break;
            case UiMethods.JournalEvent when IpcBody.Decode<JournalEventBody>(envelope.Body) is { Type: EventTypes.TurnStarted } stored
                && string.Equals(stored.Stream, _stream, StringComparison.Ordinal)
                && EventRegistry.Decode(stored.Type, stored.SchemaVersion, Encoding.UTF8.GetBytes(stored.Payload.GetRawText())) is TurnStarted { GoalTurn: { } goalTurn }:
                Continued(goalTurn);
                break;
            case UiMethods.ApprovalRequested when IpcBody.Decode<ApprovalRequestedBody>(envelope.Body) is { } asked && asked.SessionId == _session:
                await _approver.AnswerAsync(UiMessages.ReadView(asked), EndLine, asked.HelloRequired == true, asked.SessionId).ConfigureAwait(false);
                break;
            default:
                break;
        }
    }

    /// <summary>
    /// The request failed part-way and is sent again (audit 2026-12-02, P13): what was printed of its answer cannot be taken back
    /// from a terminal, so it is marked as cut off, and the answer is counted from the next attempt, which prints it anew.
    /// </summary>
    private void Withdraw()
    {
        if (_answer.Length > 0)
        {
            EndLine();
            _context.Terminal.Write($"{Dim}  (the answer was cut off; the model is asked again){Reset}\n");
        }

        _said = _said[..^_answer.Length];
        _answer = string.Empty;
    }

    /// <summary>
    /// The harness started a turn of its own to carry the goal on (plan revision 171): one quiet line says so, where the owner's
    /// message would be, and the answer is counted from that turn's.
    /// </summary>
    private void Continued(int goalTurn)
    {
        EndLine();
        _context.Terminal.Write(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Dim}  Goal continued, turn {goalTurn}{Reset}\n"));
        _answer = string.Empty;
        _said = string.Empty;
    }

    /// <summary>Prints text from the model, cleaned of everything that is not text.</summary>
    private void Say(string text)
    {
        string clean = Sanitizer.Clean(text);
        if (clean.Length > 0)
        {
            _context.Terminal.Write(clean);
            _lineOpen = clean[^1] != '\n';
        }
    }

    private void EndLine()
    {
        if (_lineOpen)
        {
            _context.Terminal.Write("\n");
            _lineOpen = false;
        }
    }

    private void ShowTool(TurnToolBody tool)
    {
        if (string.Equals(tool.State, "started", StringComparison.Ordinal))
        {
            EndLine();
            _answer = string.Empty;
            string summary = Sanitizer.Clean(tool.Summary).ReplaceLineEndings(" ");
            _context.Terminal.Write($"{Dim}  \u25b8 {Sanitizer.Clean(tool.Tool)}  {summary}{Reset}");
            _lineOpen = true;
        }
        else
        {
            _context.Terminal.Write(string.Equals(tool.State, "failed", StringComparison.Ordinal) ? $"{Dim}  \u2717{Reset}\n" : $"{Dim}  \u2713{Reset}\n");
            _lineOpen = false;
        }
    }

    /// <summary>
    /// One line for each picture the turn's answers name as a Markdown image (images out of 2026-12-05, row D-P8-110): a terminal draws
    /// none, so the line names its file, which the desktop shows in the transcript. A web address is said not to be loaded.
    /// </summary>
    private void Pictures(string said)
    {
        foreach (string line in PictureLines(said))
        {
            _context.Terminal.Write($"{Dim}  {line}{Reset}\n");
        }
    }

    /// <summary>The lines of the pictures <paramref name="said"/> names, each once, cleaned of everything that is not text.</summary>
    internal static IReadOnlyList<string> PictureLines(string said) =>
        [.. Contracts.Model.AnswerPictures.Find(said).DistinctBy(static found => found.Target, StringComparer.Ordinal)
            .Select(static found => Contracts.Model.AnswerPictureWords.Cli(Sanitizer.Clean(found.Caption).ReplaceLineEndings(" "), Sanitizer.Clean(found.Target).ReplaceLineEndings(" ")))];

    /// <summary>Completes the answer from the turn's result, which holds all of it whatever arrived as events, and says how the turn ended when that was not simply the end.</summary>
    private void Finish(TurnResultBody result)
    {
        _finished = result.TurnId;
        string clean = Sanitizer.Clean(result.FinalText);
        string shown = Sanitizer.Clean(_answer);
        Say(clean.StartsWith(shown, StringComparison.Ordinal) ? clean[shown.Length..] : "\n" + clean);
        EndLine();
        string final = result.FinalText ?? string.Empty;
        Pictures(final.StartsWith(_answer, StringComparison.Ordinal) ? _said + final[_answer.Length..] : _said[..^_answer.Length] + final);
        string? note = result.Outcome switch
        {
            TurnOutcome.EndTurn => result.BlockedOnApproval ? "an action needed approval and nobody could be asked; it was not run" : null,
            TurnOutcome.MaxTokens => "the answer reached its length limit",
            TurnOutcome.Refusal => "the model declined to answer",
            TurnOutcome.Cancelled => "the turn was cancelled",
            // Only a goal's turn, or a session with a cap of its own, is cut (row D-P8-122); a goal that goes on prints its next turn instead.
            TurnOutcome.RequestLimit => RequestLimitNote(result.Requests),
            // What the error says, the provider's words among them, is untrusted text: cleaned before it is shown (P3).
            _ => result.ErrorMessage is { Length: > 0 } said
                ? $"the turn failed: {Sanitizer.Clean(said).ReplaceLineEndings(" ").TrimEnd()}{(result.ErrorCode is { } failedCode ? $" (error {failedCode})" : string.Empty)}"
                : $"the turn failed. 'ag1s host logs' may say why.{(result.ErrorCode is { } bareCode ? $" (error {bareCode})" : string.Empty)}",
        };
        if (note is not null)
        {
            _context.Terminal.WriteError($"ag1s: {note}");
        }
    }

    /// <summary>What a turn cut at a request limit says (row D-P8-122): how far it got, and that a message carries the work on.</summary>
    internal static string RequestLimitNote(int requests) => requests > 0
        ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"the turn stopped after {requests} model requests; send a message in this session to carry on")
        : "the turn stopped at its limit of model requests; send a message in this session to carry on";
}
