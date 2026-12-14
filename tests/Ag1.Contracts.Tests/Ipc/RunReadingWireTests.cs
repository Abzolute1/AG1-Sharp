using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Json;
using Ag1.Domain.Ids;

namespace Ag1.Contracts.Tests.Ipc;

/// <summary>
/// The bodies of 2026-12-10 that make a run answerable from the command line, on the wire: <c>session.events</c>'s request and answer,
/// owner only; and a conversation call's duration, full-rights run and error code, absent when unknown so that an older reader's
/// bytes do not change.
/// </summary>
public sealed class RunReadingWireTests
{
    private static readonly SessionId Session = new(0x60a1);

    [Fact]
    public void A_page_of_a_sessions_events_is_asked_for_and_answered_under_these_names_and_only_the_owner_may_ask()
    {
        string asked = JsonSerializer.Serialize(new SessionEventsReadBody(Session, 40, 100), IpcJsonContext.Default.SessionEventsReadBody);
        SessionEventsReadBody defaults = JsonSerializer.Deserialize("{\"sessionId\":\"" + Session + "\"}", IpcJsonContext.Default.SessionEventsReadBody)!;
        string answered = JsonSerializer.Serialize(new SessionEventsBody([], More: true), IpcJsonContext.Default.SessionEventsBody);

        Assert.Equal("{\"sessionId\":\"" + Session + "\",\"afterStreamSeq\":40,\"max\":100}", asked);
        Assert.Equal((0L, SessionEventsBody.MostEvents), (defaults.AfterStreamSeq, defaults.Max));
        Assert.Equal("{\"events\":[],\"more\":true}", answered);
        Assert.Equal("session.events", SessionMethods.Events);
        Assert.Contains(SessionMethods.Events, UiMethods.OwnerOnly, StringComparer.Ordinal);
        Assert.Equal("session.attend", SessionMethods.Attend);
        Assert.Contains(SessionMethods.Attend, UiMethods.OwnerOnly, StringComparer.Ordinal);
    }

    [Fact]
    public void A_calls_duration_full_rights_run_and_error_code_are_written_when_known_and_left_out_otherwise()
    {
        var known = new ConversationCallBody("c1", "shell", "dir", "{}", "failed", "exit 1 (AG1-TLS-004)") { ElapsedMs = 850, FullRights = true, ErrorCode = "AG1-TLS-004" };
        var unknown = new ConversationCallBody("c2", "read", "a.txt", "{}", "pending", null);

        string written = JsonSerializer.Serialize(known, IpcJsonContext.Default.ConversationCallBody);
        string plain = JsonSerializer.Serialize(unknown, IpcJsonContext.Default.ConversationCallBody);

        Assert.Contains("\"elapsedMs\":850,\"fullRights\":true,\"errorCode\":\"AG1-TLS-004\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("elapsedMs", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("fullRights", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("errorCode", plain, StringComparison.Ordinal);
        Assert.Equal(known, JsonSerializer.Deserialize(written, IpcJsonContext.Default.ConversationCallBody));
    }
}
