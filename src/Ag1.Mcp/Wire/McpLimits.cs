namespace Ag1.Mcp.Wire;

/// <summary>
/// The limits of P7.4 contract 1 (plan revision 104, design notes C3), with the call timing and the notification
/// bound of the audit of 2026-12-02 (T3, T10).
/// </summary>
public static class McpLimits
{
    /// <summary>The largest message, in bytes, not counting its line's end (1 MiB).</summary>
    public const int MaxMessageBytes = 1024 * 1024;

    /// <summary>The most bytes one operation may read in responses and the server's requests (8 MiB).</summary>
    public const long MaxOperationBytes = 8L * 1024 * 1024;

    /// <summary>The most responses and server requests one operation may read; notifications are counted apart.</summary>
    public const int MaxOperationMessages = 128;

    /// <summary>The most notifications one operation may read (logging, progress, a changed list).</summary>
    public const int MaxOperationNotifications = 10_000;

    /// <summary>The most bytes of notifications one operation may read (16 MiB).</summary>
    public const long MaxNotificationBytes = 16L * 1024 * 1024;

    /// <summary>The deepest nesting of objects and arrays in a message.</summary>
    public const int MaxDepth = 32;

    /// <summary>The most values in a message: each object, array, string, number, <c>true</c>, <c>false</c> and <c>null</c>.</summary>
    public const int MaxNodes = 20_000;

    /// <summary>The most pages of <c>tools/list</c> one catalog may take.</summary>
    public const int MaxListPages = 32;

    /// <summary>The most tools one server's catalog may hold.</summary>
    public const int MaxTools = 1_024;

    /// <summary>The longest tool name, in characters.</summary>
    public const int MaxToolNameLength = 128;

    /// <summary>The most characters of a JSON-RPC error's message that reach the model (2 KiB).</summary>
    public const int MaxErrorMessageChars = 2048;

    /// <summary>The time limit of a handshake, a page of <c>tools/list</c> and a ping.</summary>
    public static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How long a call may go without word from the server when its registration says nothing; progress resets it.</summary>
    public static readonly TimeSpan DefaultCallIdle = TimeSpan.FromSeconds(60);

    /// <summary>How long a call may take, progress or not, when its registration says nothing.</summary>
    public static readonly TimeSpan DefaultCallMax = TimeSpan.FromMinutes(5);

    /// <summary>The longest time any registration may give a call.</summary>
    public static readonly TimeSpan MaxCallTimeout = TimeSpan.FromHours(1);
}
