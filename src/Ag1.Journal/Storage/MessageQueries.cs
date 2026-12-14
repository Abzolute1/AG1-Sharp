using System.Text.Json;
using Ag1.Contracts.Events;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Journal.Storage;

/// <summary>
/// The recorded messages of a session as the journal can see them (schema 6, D13): a message's digest is in the
/// <c>context.recorded</c> event that recorded it, and its content is the blob of that digest. Only a connection that
/// can reach the blobs (the writer's) answers; every other one, and every read that fails or does not verify, refuses,
/// so a rule that depends on a message fails closed. A message is looked for among the session's <c>context.recorded</c> events
/// only, newest first, with no other event read (audit 2026-12-02, J13): the message a compaction keeps from is a recent one.
/// </summary>
internal sealed class MessageQueries
{
    private const int Page = 500;
    private const string ToolResultRole = "tool-result";
    private const string UserRole = "user";

    private static readonly string[] Recorded = [EventTypes.ContextRecorded];

    private readonly StreamQueries _streams;
    private readonly JournalPaths? _paths;

    public MessageQueries(StreamQueries streams, JournalPaths? paths)
    {
        _streams = streams;
        _paths = paths;
    }

    /// <summary>Whether message <paramref name="messageSeq"/> of the session is a tool result.</summary>
    public bool IsToolResult(SessionId sessionId, long messageSeq) => IsRole(sessionId, messageSeq, ToolResultRole);

    /// <summary>Whether message <paramref name="messageSeq"/> of the session is the user's (audit 2026-12-02, V7).</summary>
    public bool IsUserMessage(SessionId sessionId, long messageSeq) => IsRole(sessionId, messageSeq, UserRole);

    /// <summary>Whether message <paramref name="messageSeq"/> of the session has the role <paramref name="expected"/>.</summary>
    private bool IsRole(SessionId sessionId, long messageSeq, string expected)
    {
        if (_paths is null)
        {
            throw new JournalException(ErrorCodes.PreconditionViolated, "This connection cannot read the stored messages.");
        }

        Sha256Digest digest = FindDigest(sessionId, messageSeq)
            ?? throw new JournalException(ErrorCodes.ProjectionMismatch, $"Message {messageSeq} of session {sessionId} has no record.");
        byte[] content;
        try
        {
            content = File.ReadAllBytes(_paths.BlobFile(digest));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new JournalException(ErrorCodes.PreconditionViolated, $"Message {messageSeq} of session {sessionId} cannot be read.", error);
        }

        if (Sha256Digest.Compute(content) != digest)
        {
            throw new JournalException(ErrorCodes.ProjectionMismatch, $"The stored content of message {messageSeq} of session {sessionId} does not match its digest.");
        }

        try
        {
            using JsonDocument message = JsonDocument.Parse(content);
            return message.RootElement.ValueKind == JsonValueKind.Object
                && message.RootElement.TryGetProperty("role", out JsonElement role)
                && role.ValueKind == JsonValueKind.String
                ? string.Equals(role.GetString(), expected, StringComparison.Ordinal)
                : throw new JournalException(ErrorCodes.PreconditionViolated, $"Message {messageSeq} of session {sessionId} has no role.");
        }
        catch (JsonException error)
        {
            throw new JournalException(ErrorCodes.PreconditionViolated, $"Message {messageSeq} of session {sessionId} is not a stored message.", error);
        }
    }

    private Sha256Digest? FindDigest(SessionId sessionId, long messageSeq)
    {
        StreamId stream = StreamId.ForSession(sessionId);
        long before = 0;
        while (true)
        {
            List<StoredEvent> page = _streams.ReadStreamOfTypes(stream, Recorded, before, Page, newestFirst: true);
            foreach (StoredEvent stored in page)
            {
                if (EventRegistry.Decode(stored.Type, stored.SchemaVersion, stored.Payload) is ContextRecorded recorded
                    && recorded.Messages.FirstOrDefault(m => m.MessageSeq == messageSeq) is { } message)
                {
                    return message.Digest;
                }
            }

            if (page.Count < Page)
            {
                return null;
            }

            before = page[^1].StreamSeq;
        }
    }
}
