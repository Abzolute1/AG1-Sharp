using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Testing;

namespace Ag1.Domain.Tests.Primitives;

public sealed class ScalarTests
{
    [Fact]
    public void Epoch_orders_and_advances()
    {
        var first = new Epoch(1);

        Assert.Equal(new Epoch(2), first.Next());
        Assert.True(first < first.Next());
        Assert.True(first.Next() > first);
        Assert.True(first <= new Epoch(1));
        Assert.True(first >= new Epoch(1));
        Assert.Equal(-1, first.CompareTo(first.Next()));
        Assert.Equal("1", first.ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Epoch(-1));
        Assert.Throws<OverflowException>(() => new Epoch(int.MaxValue).Next());
    }

    [Fact]
    public void Seq_orders_and_advances()
    {
        Assert.Equal(0, Seq.None.Value);
        Assert.Equal(new Seq(1), Seq.None.Next());
        Assert.True(Seq.None < new Seq(1));
        Assert.True(new Seq(2) > new Seq(1));
        Assert.True(new Seq(2) >= new Seq(2));
        Assert.True(new Seq(2) <= new Seq(2));
        Assert.Equal(1, new Seq(2).CompareTo(new Seq(1)));
        Assert.Equal("42", new Seq(42).ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => new Seq(-1));
    }

    [Fact]
    public void StreamVersion_orders_and_advances()
    {
        Assert.Equal(0, StreamVersion.Empty.Value);
        Assert.Equal(new StreamVersion(3), StreamVersion.Empty.Advance(3));
        Assert.True(StreamVersion.Empty < new StreamVersion(1));
        Assert.True(new StreamVersion(1) > StreamVersion.Empty);
        Assert.True(new StreamVersion(1) >= new StreamVersion(1));
        Assert.True(new StreamVersion(1) <= new StreamVersion(1));
        Assert.Equal(0, new StreamVersion(5).CompareTo(new StreamVersion(5)));
        Assert.Equal("5", new StreamVersion(5).ToString());
        Assert.Throws<ArgumentOutOfRangeException>(() => new StreamVersion(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => StreamVersion.Empty.Advance(-1));
    }

    [Fact]
    public void StreamId_names_workspace_streams()
    {
        var workspace = new WorkspaceId(7);
        StreamId stream = StreamId.ForWorkspace(workspace);

        Assert.Equal("workspace/wsp_00000000000000000000000000000007", stream.Value);
        Assert.Equal(StreamKind.Workspace, stream.Kind);
        Assert.True(stream.TryGetWorkspaceId(out WorkspaceId parsed));
        Assert.Equal(workspace, parsed);
        Assert.False(stream.TryGetSessionId(out _));
        Assert.False(StreamId.Journal.TryGetWorkspaceId(out _));
        Assert.Equal(stream, StreamId.Parse(stream.Value));
    }

    [Fact]
    public void StreamId_names_the_one_policy_stream()
    {
        Assert.Equal("policy", StreamId.Policy.Value);
        Assert.Equal(StreamKind.Policy, StreamId.Policy.Kind);
        Assert.Equal(StreamId.Policy, StreamId.Parse("policy"));
        Assert.NotEqual(StreamId.Journal, StreamId.Policy);
        Assert.False(StreamId.Policy.TryGetSessionId(out _));
        Assert.False(StreamId.Policy.TryGetWorkspaceId(out _));
    }

    [Fact]
    public void StreamId_names_the_journal_and_session_streams()
    {
        SessionId session = SessionId.New(new SequentialIdSource());
        StreamId stream = StreamId.ForSession(session);

        Assert.Equal("journal", StreamId.Journal.Value);
        Assert.Equal(StreamKind.Journal, StreamId.Journal.Kind);
        Assert.Equal(StreamId.Journal, default(StreamId));
        Assert.False(StreamId.Journal.TryGetSessionId(out _));

        Assert.Equal("session/ses_00000000000000000000000000000001", stream.ToString());
        Assert.Equal(StreamKind.Session, stream.Kind);
        Assert.True(stream.TryGetSessionId(out SessionId parsed));
        Assert.Equal(session, parsed);
        Assert.Equal(stream, StreamId.Parse(stream.Value));
        Assert.Equal(stream.GetHashCode(), StreamId.Parse(stream.Value).GetHashCode());
        Assert.Equal(StreamId.Journal, StreamId.Parse("journal"));
        Assert.NotEqual(StreamId.Journal, stream);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Journal")]
    [InlineData("journal ")]
    [InlineData("session/")]
    [InlineData("session/wsp_00000000000000000000000000000001")]
    [InlineData("session/ses_0000000000000000000000000000001")]
    [InlineData("workspace/wsp_0000000000000000000000000000001")]
    [InlineData("workspace/ses_00000000000000000000000000000001")]
    [InlineData("workspace/")]
    [InlineData("policy/")]
    [InlineData("Policy")]
    public void StreamId_rejects_unknown_names(string text)
    {
        Assert.False(StreamId.TryParse(text, out _));
        MalformedValueException error = Assert.Throws<MalformedValueException>(() => StreamId.Parse(text));
        Assert.Equal(ErrorCodes.StreamIdMalformed, error.Code);
    }

    [Fact]
    public void Timestamp_has_one_fixed_width_utc_form()
    {
        var instant = new DateTimeOffset(2026, 11, 15, 9, 8, 7, TimeSpan.Zero).AddTicks(1_234_567);
        string text = UtcTimestamp.ToText(instant);

        Assert.Equal("2026-11-15T09:08:07.1234567Z", text);
        Assert.Equal(UtcTimestamp.TextLength, text.Length);
        Assert.Equal(instant, UtcTimestamp.Parse(text));
        Assert.Equal(text, UtcTimestamp.ToText(instant.ToOffset(TimeSpan.FromHours(5))));
    }

    [Fact]
    public void Timestamp_text_order_is_chronological_order()
    {
        DateTimeOffset early = TestClock.Start;
        DateTimeOffset late = early.AddTicks(1);

        Assert.True(string.CompareOrdinal(UtcTimestamp.ToText(early), UtcTimestamp.ToText(late)) < 0);
        Assert.True(string.CompareOrdinal(UtcTimestamp.ToText(late), UtcTimestamp.ToText(early.AddYears(1))) < 0);
    }

    [Theory]
    [InlineData("")]
    [InlineData("2026-11-15T09:08:07Z")]
    [InlineData("2026-11-15T09:08:07.123456Z")]
    [InlineData("2026-11-15T09:08:07.1234567")]
    [InlineData("2026-11-15 09:08:07.1234567Z")]
    [InlineData("2026-11-15T09:08:07.1234567+01:00")]
    [InlineData("2026-13-15T09:08:07.1234567Z")]
    public void Timestamp_rejects_other_forms(string text)
    {
        Assert.False(UtcTimestamp.TryParse(text, out _));
        MalformedValueException error = Assert.Throws<MalformedValueException>(() => UtcTimestamp.Parse(text));
        Assert.Equal(ErrorCodes.TimestampMalformed, error.Code);
    }
}
