using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Domain.Ids;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>An owner message addressed to a single running turn. The sending UI keeps its draft until the Host acknowledges it.</summary>
public sealed partial class TurnUpdate : ObservableObject
{
    private readonly HostConnection _connection;
    private readonly SessionId _session;
    private readonly Action _refresh;
    private bool _waiting;

    internal TurnUpdate(HostConnection connection, SessionId session, Action refresh)
    {
        _connection = connection;
        _session = session;
        _refresh = refresh;
    }

    /// <summary>The line above the composer while an update waits or if it could not be sent.</summary>
    [ObservableProperty]
    public partial string? Status { get; private set; }

    internal bool CanSend(string text) =>
        _connection.IsOwner && text.Length is > 0 and <= Contracts.Events.ContextRecorded.MaxSteeringChars && text[0] != '/';

    internal void Clear()
    {
        if (!_waiting)
        {
            Status = null;
        }
    }

    internal async Task<bool> SendAsync(string turnId, string text)
    {
        if (_waiting)
        {
            Status = "An update is already waiting. Keep typing or press Ctrl+Enter to queue your next message.";
            return false;
        }

        _waiting = true;
        Status = "After this step · " + text.ReplaceLineEndings(" ");
        try
        {
            var request = new TurnSteerBody(_session, TurnId.Parse(turnId), text);
            // Like the initial send, this request belongs to the chat even if its view is replaced.
            TurnSteerResultBody reply = await _connection.CallAsync<TurnSteerBody, TurnSteerResultBody>(UiMethods.TurnSteer, request, CancellationToken.None).ConfigureAwait(true);
            Status = reply.Recorded ? null : "The turn ended or already has an update. Your message is back in the draft.";
            _refresh();
            return reply.Recorded;
        }
        catch (HostCallException refused)
        {
            Status = HostRefusals.Words(refused, "The update could not be sent. Press Ctrl+Enter to queue it.");
            return false;
        }
        catch (Exception ended) when (ended is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Never retry a request after an ambiguous disconnect. The journal may already contain it.
            Status = "The connection closed. Check the chat for your update before sending it again.";
            return false;
        }
        finally
        {
            _waiting = false;
        }
    }
}
