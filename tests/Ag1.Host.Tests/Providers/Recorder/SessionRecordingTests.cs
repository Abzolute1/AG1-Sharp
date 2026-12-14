using Ag1.Domain.Ids;
using Ag1.Host.Sessions;
using Ag1.Testing.Manifest;

namespace Ag1.Host.Tests.Providers.Recorder;

/// <summary>
/// The file of one loaded session's recording (P5.4 contract 11; plan revision 66,
/// design notes C3): <c>&lt;sessionId&gt;-&lt;n&gt;.jsonl</c>, created new with the first
/// free <c>n</c> from 1 and appended to afterwards; never opened before its session is named.
/// </summary>
public sealed class SessionRecordingTests : IDisposable
{
    private static readonly SessionId Session = new(7);

    private readonly string _directory = TestManifest.CreateFolder("ag1s-recording-");

    [Fact]
    public void The_first_open_creates_the_first_free_number_and_later_opens_append_to_it()
    {
        File.WriteAllText(Path.Combine(_directory, $"{Session}-1.jsonl"), "earlier\n");
        File.WriteAllText(Path.Combine(_directory, $"{Session}-2.jsonl"), "earlier\n");
        var recording = new SessionRecording(_directory);
        recording.Bind(Session);

        Write(recording.Open(create: true), "one\n");
        Write(recording.Open(create: false), "two\n");

        string path = Path.Combine(_directory, $"{Session}-3.jsonl");
        Assert.Equal(path, recording.Path);
        Assert.Equal("one\ntwo\n", File.ReadAllText(path));
        Assert.Equal("earlier\n", File.ReadAllText(Path.Combine(_directory, $"{Session}-1.jsonl")));
        Assert.Equal("earlier\n", File.ReadAllText(Path.Combine(_directory, $"{Session}-2.jsonl")));
    }

    [Fact]
    public void A_second_recording_of_a_session_creates_a_file_of_its_own()
    {
        var first = new SessionRecording(_directory);
        var second = new SessionRecording(_directory);
        first.Bind(Session);
        second.Bind(Session);

        Write(first.Open(create: true), "first\n");
        Write(second.Open(create: true), "second\n");

        Assert.Equal(Path.Combine(_directory, $"{Session}-1.jsonl"), first.Path);
        Assert.Equal(Path.Combine(_directory, $"{Session}-2.jsonl"), second.Path);
        Assert.Equal("first\n", File.ReadAllText(first.Path!));
    }

    [Fact]
    public void A_recording_whose_session_is_not_named_or_whose_directory_is_gone_is_not_opened()
    {
        var unnamed = new SessionRecording(_directory);
        var gone = new SessionRecording(Path.Combine(_directory, "gone"));
        gone.Bind(Session);

        // A stream opened by mistake is closed at once, so that the directory can still be removed.
        Assert.Throws<IOException>(() => unnamed.Open(create: true).Dispose());
        Assert.Throws<DirectoryNotFoundException>(() => gone.Open(create: true).Dispose());
        Assert.Empty(Directory.GetFiles(_directory));
    }

    public void Dispose() => TestManifest.DeleteFolder(_directory);

    private static void Write(Stream stream, string text)
    {
        using (stream)
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
        }
    }
}
