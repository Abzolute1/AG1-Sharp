using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;
using Ag1.Domain.Ports;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The start (the owner's of 2026-12-12): a greeting by the part of the day, picked when shown and kept while shown; no chat before the
/// first send; the send opens the chat and sends the text; a chat that cannot be opened keeps the text and says why; and the three
/// points on the very first open only. The clock, the random pick and the chat are the test's own.
/// </summary>
public sealed class ChatStartTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void A_new_chat_has_a_stable_prompt_until_greetings_are_enabled()
    {
        var start = new ChatStart(new Opening(), new InlineUi(), greetingFile: null, new Clock(8, 0), new Sequence(0));
        start.Show("model", sessions: 1, workspaceId: null);
        Assert.Equal(ChatStart.Heading, start.Line, StringComparer.Ordinal);
        start.Hide();
        start.Show("model", sessions: 1, workspaceId: null, varyGreetings: true);
        Assert.Contains(start.Line, Greetings.Morning, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(4, 59, "Night")]
    [InlineData(5, 0, "Morning")]
    [InlineData(11, 59, "Morning")]
    [InlineData(12, 0, "Afternoon")]
    [InlineData(17, 59, "Afternoon")]
    [InlineData(18, 0, "Evening")]
    [InlineData(22, 59, "Evening")]
    [InlineData(23, 0, "Night")]
    [InlineData(0, 0, "Night")]
    public void The_line_is_one_of_its_part_of_the_day_by_the_local_hour(int hour, int minute, string part)
    {
        IReadOnlyList<string> lines = part switch
        {
            "Morning" => Greetings.Morning,
            "Afternoon" => Greetings.Afternoon,
            "Evening" => Greetings.Evening,
            _ => Greetings.Night,
        };
        var start = new ChatStart(new Opening(), new InlineUi(), greetingFile: null, new Clock(hour, minute), new Sequence(3));

        start.Show("sonnet", sessions: 1, workspaceId: null, varyGreetings: true);

        Assert.Contains(start.Line, lines, StringComparer.Ordinal);
        Assert.Equal(12, lines.Count);
    }

    [Fact]
    public void The_line_stays_while_the_start_is_shown_and_is_picked_again_when_it_comes_back()
    {
        var clock = new Clock(23, 30);
        var start = new ChatStart(new Opening(), new InlineUi(), greetingFile: null, clock, new Sequence(0, 1));
        start.Show("sonnet", sessions: 1, workspaceId: null, varyGreetings: true);
        Assert.Equal(Greetings.Night[0], start.Line);

        clock.Hour = 9;
        start.Show("sonnet", sessions: 1, workspaceId: "wsp_f", varyGreetings: true);
        Assert.Equal(Greetings.Night[0], start.Line);
        Assert.Equal("wsp_f", start.WorkspaceId);

        start.Hide();
        start.Show("sonnet", sessions: 1, workspaceId: null, varyGreetings: true);
        Assert.Equal(Greetings.Morning[1], start.Line);
    }

    [Fact]
    public async Task Nothing_is_opened_before_a_send_and_a_send_opens_the_chat_and_sends_the_text()
    {
        var opening = new Opening();
        var start = new ChatStart(opening, new InlineUi(), greetingFile: null, new Clock(19, 0), new Sequence(0));
        start.Show("sonnet", sessions: 0, workspaceId: "wsp_f");
        start.Text = "   ";
        await start.SendAsync(Ct);
        Assert.Empty(opening.Opened);

        start.Text = "  Tidy the notes folder.  ";
        await start.SendAsync(Ct);

        Assert.Equal(["wsp_f"], opening.Opened);
        Assert.Equal([("ses_1", "Tidy the notes folder.")], opening.Sent);
        Assert.Equal(string.Empty, start.Text);
        Assert.False(start.IsShown);
        Assert.False(start.IsSending);
        Assert.Null(start.Notice);
    }

    [Fact]
    public async Task A_chat_that_cannot_be_opened_keeps_the_text_and_says_why()
    {
        var opening = new Opening { Refusal = "No folder is granted yet." };
        var start = new ChatStart(opening, new InlineUi(), greetingFile: null, new Clock(19, 0), new Sequence(0));
        start.Show("sonnet", sessions: 0, workspaceId: null);
        start.Text = "Plan the trip to Oslo";

        await start.SendAsync(Ct);

        Assert.Equal("Plan the trip to Oslo", start.Text);
        Assert.Equal("No folder is granted yet.", start.Notice);
        Assert.True(start.IsShown);
        Assert.False(start.IsSending);
        Assert.Empty(opening.Sent);

        opening.Refusal = null;
        opening.Throws = true;
        await start.SendAsync(Ct);
        Assert.Equal("Plan the trip to Oslo", start.Text);
        Assert.Equal("The chat could not be started.", start.Notice);
    }

    [Fact]
    public void The_points_show_on_the_very_first_open_only_and_leaving_the_start_marks_the_data_directory_greeted()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ag1s-start-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)));
        string file = Greeting.FileIn(folder);
        try
        {
            Assert.Equal(Path.Combine(folder, "desktop", "greeted.txt"), file);
            var start = new ChatStart(new Opening(), new InlineUi(), file, new Clock(8, 0), new Sequence(0));
            start.Show("sonnet", sessions: 0, workspaceId: null);
            Assert.True(start.ShowsPoints);
            Assert.Equal(3, ChatStart.Points.Count);
            Assert.False(File.Exists(file));

            start.Hide();
            Assert.False(start.ShowsPoints);
            Assert.Equal(file, Assert.Single(Directory.GetFiles(Path.GetDirectoryName(file)!)));
            start.Show("sonnet", sessions: 0, workspaceId: null);
            Assert.False(start.ShowsPoints);

            // An installation with sessions is never shown them, and is marked greeted.
            File.Delete(file);
            var existing = new ChatStart(new Opening(), new InlineUi(), file, new Clock(8, 0), new Sequence(0));
            existing.Show("sonnet", sessions: 2, workspaceId: null);
            Assert.False(existing.ShowsPoints);
            Assert.True(File.Exists(file));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class Opening : IChatOpening
    {
        public List<string?> Opened { get; } = [];

        public List<(string, string)> Sent { get; } = [];

        public string? Refusal { get; set; }

        public bool Throws { get; set; }

        public Task<(string? SessionId, string? Notice)> OpenAsync(string? workspaceId, CancellationToken cancellationToken)
        {
            Opened.Add(workspaceId);
            if (Throws)
            {
                throw new IOException("The connection ended.");
            }

            return Task.FromResult(Refusal is null ? ("ses_" + Opened.Count, (string?)null) : ((string?)null, Refusal));
        }

        public Task<bool> SendAsync(string sessionId, string text, CancellationToken cancellationToken, string? picture = null)
        {
            Sent.Add((sessionId, text));
            return Task.FromResult(true);
        }
    }

    private sealed class Clock(int hour, int minute) : TimeProvider
    {
        public int Hour { get; set; } = hour;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new(2026, 12, 9, Hour, minute, 0, TimeSpan.Zero);
    }

    /// <summary>A pick that gives the numbers it was handed, in turn.</summary>
    private sealed class Sequence(params uint[] picks) : IRandomSource
    {
        private int _next;

        public void Fill(Span<byte> destination) => System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(destination, picks[_next++ % picks.Length]);
    }
}
