using Ag1.Domain.Ids;

namespace Ag1.Host.Sessions;

/// <summary>
/// Where one loaded session is recorded (P5.4 contract 11; plan revision 66, design notes
/// C3): <c>&lt;sessionId&gt;-&lt;n&gt;.jsonl</c> in the record directory, with <c>n</c> the first number from 1 whose
/// file does not exist yet. The file is created new at the session's first request, so a session that is loaded again
/// never overwrites an earlier recording, and one that sends no request leaves none.
/// </summary>
internal sealed class SessionRecording(string directory)
{
    private SessionId? _session;
    private string? _path;

    /// <summary>The recording's file once it has been created.</summary>
    public string? Path => _path;

    /// <summary>Names the session, which the Host knows only once the session exists; before any request.</summary>
    public void Bind(SessionId sessionId) => _session = sessionId;

    /// <summary>Opens the recording for appending, creating it new when <paramref name="create"/> is true.</summary>
    /// <exception cref="IOException">The file cannot be created or opened.</exception>
    public Stream Open(bool create)
    {
        if (!create && _path is { } path)
        {
            return new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        }

        SessionId session = _session ?? throw new IOException("A recording is opened before its session is named.");
        for (int number = 1; ; number++)
        {
            string candidate = System.IO.Path.Combine(directory, $"{session}-{number}.jsonl");
            try
            {
                var created = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
                _path = candidate;
                return created;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // An earlier recording of this session: the next number.
            }
        }
    }
}
