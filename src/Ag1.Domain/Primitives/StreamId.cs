using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;

namespace Ag1.Domain.Primitives;

/// <summary>
/// The name of a journal stream: <c>journal</c>, <c>policy</c>, <c>session/&lt;sessionId&gt;</c> or <c>workspace/&lt;workspaceId&gt;</c>
/// (design spec §7.3.1).
/// A batch never spans streams. The default value is the <c>journal</c> stream.
/// </summary>
public readonly record struct StreamId
{
    private const string JournalName = "journal";
    private const string SessionPrefix = "session/";
    private const string WorkspacePrefix = "workspace/";
    private const string PolicyName = "policy";

    private readonly string? _value;

    private StreamId(string value, StreamKind kind)
    {
        _value = value;
        Kind = kind;
    }

    /// <summary>The stream that carries epoch and recovery events.</summary>
    public static StreamId Journal => new(JournalName, StreamKind.Journal);

    /// <summary>The one stream that holds the policy: its mode and the user's rules.</summary>
    public static StreamId Policy => new(PolicyName, StreamKind.Policy);

    /// <summary>Which family this stream belongs to.</summary>
    public StreamKind Kind { get; }

    /// <summary>The stream name.</summary>
    public string Value => _value ?? JournalName;

    /// <summary>The stream of one session.</summary>
    public static StreamId ForSession(SessionId sessionId) =>
        new(string.Concat(SessionPrefix, sessionId.ToString()), StreamKind.Session);

    /// <summary>The stream of one workspace: its grants and contained launches.</summary>
    public static StreamId ForWorkspace(WorkspaceId workspaceId) =>
        new(string.Concat(WorkspacePrefix, workspaceId.ToString()), StreamKind.Workspace);

    /// <summary>Parses a stream name.</summary>
    /// <exception cref="MalformedValueException">The text names no stream known to this schema version.</exception>
    public static StreamId Parse(string text) =>
        TryParse(text, out StreamId stream)
            ? stream
            : throw new MalformedValueException(ErrorCodes.StreamIdMalformed, "A stream is 'journal', 'policy', 'session/<sessionId>' or 'workspace/<workspaceId>'.");

    /// <summary>Parses a stream name without throwing.</summary>
    public static bool TryParse([NotNullWhen(true)] string? text, out StreamId stream)
    {
        if (string.Equals(text, JournalName, StringComparison.Ordinal))
        {
            stream = Journal;
            return true;
        }

        if (string.Equals(text, PolicyName, StringComparison.Ordinal))
        {
            stream = Policy;
            return true;
        }

        if (text is not null
            && text.StartsWith(SessionPrefix, StringComparison.Ordinal)
            && SessionId.TryParse(text[SessionPrefix.Length..], out SessionId sessionId))
        {
            stream = ForSession(sessionId);
            return true;
        }

        if (text is not null
            && text.StartsWith(WorkspacePrefix, StringComparison.Ordinal)
            && WorkspaceId.TryParse(text[WorkspacePrefix.Length..], out WorkspaceId workspaceId))
        {
            stream = ForWorkspace(workspaceId);
            return true;
        }

        stream = default;
        return false;
    }

    /// <summary>Returns the workspace whose stream this is, when it is a workspace stream.</summary>
    public bool TryGetWorkspaceId(out WorkspaceId workspaceId)
    {
        if (Kind == StreamKind.Workspace)
        {
            workspaceId = WorkspaceId.Parse(Value[WorkspacePrefix.Length..]);
            return true;
        }

        workspaceId = default;
        return false;
    }

    /// <summary>Returns the session whose stream this is, when it is a session stream.</summary>
    public bool TryGetSessionId(out SessionId sessionId)
    {
        if (Kind == StreamKind.Session)
        {
            sessionId = SessionId.Parse(Value[SessionPrefix.Length..]);
            return true;
        }

        sessionId = default;
        return false;
    }

    /// <summary>Value equality is by name.</summary>
    public bool Equals(StreamId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);

    /// <inheritdoc />
    public override string ToString() => Value;
}
