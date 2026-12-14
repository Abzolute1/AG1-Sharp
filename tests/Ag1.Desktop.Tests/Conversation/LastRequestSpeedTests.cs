using System.Globalization;
using Ag1.Contracts.Events;
using Ag1.Contracts.Ipc;
using Ag1.Contracts.Model;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Microsoft.Extensions.Time.Testing;

namespace Ag1.Desktop.Tests.Conversation;

/// <summary>
/// The decode speed of a server that gives its counters once, at the request's end (Strata, the owner's of 2026-12-13): llama.cpp's names
/// in one <c>timings</c> per request. When that request ends its own speed, <c>predicted_n</c> over <c>predicted_ms</c>, is said where the
/// live figure is, marked as the last request's, and kept until the next request ends with its own, a live figure starts, or another
/// session is opened. The counters are test data in Strata's shape.
/// </summary>
public sealed class LastRequestSpeedTests
{
    private const string Turn = "trn_a";
    private static readonly SessionId Session = SessionId.Parse("ses_0000000000000000000000000000000a");
    private static readonly TurnId First = TurnId.Parse("trn_0000000000000000000000000000000a");

    [Fact]
    public void A_request_that_gave_its_counters_once_at_its_end_shows_its_own_speed_when_it_ends_and_keeps_it()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);

        // 937 tokens in 5,000 ms of the server's decode time: 187.4 tokens a second, given once with the request's last chunk.
        speed.Sample(Turn, 937, 5_000_000);
        speed.Tick();
        Assert.Equal(string.Empty, speed.Text);
        speed.Restart();
        Assert.Equal((Figure(187.4), true, false), (speed.Text, speed.IsLast, speed.IsActive));

        // The next request is sent and read, a tool runs, the turn's end is read again: the figure stays.
        speed.Restart();
        speed.Sample(Turn, 0, 0);
        speed.Tick();
        Assert.Equal((Figure(187.4), true), (speed.Text, speed.IsLast));

        // The next request ends with its own figure, which takes the place of the first.
        speed.Sample("trn_b", 500, 4_000_000);
        speed.Tick();
        Assert.Equal(Figure(187.4), speed.Text);
        speed.Restart();
        Assert.Equal((Figure(125.0), true), (speed.Text, speed.IsLast));
    }

    [Fact]
    public void A_live_figure_takes_the_place_of_the_last_requests_and_its_end_takes_both_away()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);
        speed.Sample(Turn, 937, 5_000_000);
        speed.Restart();

        // llama.cpp's counters per token, 40 a second: the live figure, as it always was.
        for (int token = 1; token <= 40; token++)
        {
            speed.Sample("trn_b", token, (token - 1) * 25_000L);
            time.Advance(TimeSpan.FromMilliseconds(25));
        }

        speed.Tick();
        Assert.Equal((Figure(40.0), false), (speed.Text, speed.IsLast));
        speed.Restart();
        Assert.Equal((string.Empty, false), (speed.Text, speed.IsLast));
    }

    [Fact]
    public void No_figure_when_the_server_gave_no_decode_time_and_a_lone_sample_left_standing_is_said_once_it_stands_still()
    {
        var time = new FakeTimeProvider();
        var speed = new DecodeSpeed(time);
        speed.Sample(Turn, 12, 0);
        speed.Restart();
        Assert.Equal((string.Empty, false), (speed.Text, speed.IsLast));

        // Its request's end was read before the counters came: once they stand still as long as a live figure lasts, they are its whole.
        speed.Sample(Turn, 300, 2_000_000);
        time.Advance(DecodeSpeed.Gone);
        speed.Tick();
        Assert.Equal((Figure(150.0), true, false), (speed.Text, speed.IsLast, speed.IsActive));
    }

    [Fact]
    public async Task The_conversation_keeps_the_figure_given_at_the_end_whether_it_comes_before_or_after_the_turns_end_is_read()
    {
        ConversationBody read = new([Recorded(open: true)], More: false);
        await using ScriptedConnection host = await ScriptedConnection.OpenAsync(script => script
            .Answer<ConversationReadBody, ConversationBody>(UiMethods.ConversationRead, _ => Task.FromResult(Volatile.Read(ref read))));
        var ui = new InlineUi();
        await using var conversation = new ConversationViewModel(host.Connection, ui, TypedId.Format(Session));
        await conversation.LoadAsync(TestContext.Current.CancellationToken);

        // Before: Strata's one timings, then the turn's end read again.
        conversation.OnEvent(Rate(937, 5_000_000));
        Volatile.Write(ref read, new ConversationBody([Recorded(open: false)], More: false));
        conversation.OnEvent(Ended());
        await InlineUi.UntilAsync(conversation, static view => view.Transcript.Open is null, TestContext.Current.CancellationToken);
        Assert.Equal((Figure(187.4), true), ui.Read(() => (conversation.Speed.Text, conversation.Speed.IsLast)));

        // After: the turn's end already read, the timings of its last request come: said at once.
        conversation.OnEvent(Rate(500, 4_000_000));
        await InlineUi.UntilAsync(() => string.Equals(conversation.Speed.Text, Figure(125.0), StringComparison.Ordinal), TestContext.Current.CancellationToken);
        Assert.Equal((true, false), ui.Read(() => (conversation.Speed.IsLast, conversation.Speed.IsActive)));
    }

    private static string Figure(double rate) => string.Create(CultureInfo.CurrentCulture, $"{rate:0.0} tok/s");

    private static Envelope Rate(int generated, long micros) =>
        new(EnvelopeKind.Event, 0, UiMethods.TurnRate, IpcBody.Encode(new TurnRateBody(Session, First, 120, 300_000, generated, micros)));

    private static Envelope Ended() =>
        new(EnvelopeKind.Event, 0, UiMethods.JournalEvent, IpcBody.Encode(new JournalEventBody(12, StreamId.ForSession(Session).ToString(), 3, EventTypes.TurnEnded, 1, DateTimeOffset.UnixEpoch, IpcBody.Encode(new EmptyBody()))));

    private static ConversationTurnBody Recorded(bool open) => new(
        First,
        Seq: 10,
        "Sort the notes.",
        PromptTruncated: false,
        [new ConversationAnswerBody(1, open ? string.Empty : "Done.", false, string.Empty, false, [], StopReason.EndTurn, 10, 10, 100)],
        open ? null : TurnOutcome.EndTurn,
        open ? null : 12,
        open ? null : 2_000);
}
