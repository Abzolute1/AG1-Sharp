using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// Counts what one operation reads (P7.4 contract 1; plan revision 104, design notes C3; audit 2026-12-02 T10).
/// Responses and the server's requests count against 128 messages and 8 MiB; its notifications (logging, progress, a changed
/// list) against their own, more generous, bound of 10,000 messages and 16 MiB, so that a chatty server can finish a long call
/// and a flooding one still cannot hold the client.
/// </summary>
public sealed class McpOperationMeter
{
    /// <summary>The messages counted so far, notifications not among them.</summary>
    public int Messages { get; private set; }

    /// <summary>The bytes of those messages.</summary>
    public long Bytes { get; private set; }

    /// <summary>The notifications counted so far.</summary>
    public int Notifications { get; private set; }

    /// <summary>The bytes of those notifications.</summary>
    public long NotificationBytes { get; private set; }

    /// <summary>Counts one message of <paramref name="bytes"/> bytes that is not a notification.</summary>
    /// <exception cref="McpException">The operation would read more than 128 messages or 8 MiB.</exception>
    public void Count(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (Messages + 1 > McpLimits.MaxOperationMessages || Bytes + bytes > McpLimits.MaxOperationBytes)
        {
            throw new McpException(ErrorCodes.McpOperationTooLarge, "The MCP operation read more than 128 messages or 8 MiB.");
        }

        Messages++;
        Bytes += bytes;
    }

    /// <summary>Counts one notification of <paramref name="bytes"/> bytes.</summary>
    /// <exception cref="McpException">The operation would read more than 10,000 notifications or 16 MiB of them.</exception>
    public void CountNotification(int bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (Notifications + 1 > McpLimits.MaxOperationNotifications || NotificationBytes + bytes > McpLimits.MaxNotificationBytes)
        {
            throw new McpException(ErrorCodes.McpOperationTooLarge, "The MCP server sent more than 10,000 notifications or 16 MiB of them in one operation.");
        }

        Notifications++;
        NotificationBytes += bytes;
    }
}
