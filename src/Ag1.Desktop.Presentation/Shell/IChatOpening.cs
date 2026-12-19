namespace Ag1.Desktop.Presentation.Shell;

/// <summary>What the start (<see cref="ChatStart"/>) needs of the shell: a chat opened as New session opens one, and its first message sent.</summary>
public interface IChatOpening
{
    /// <summary>Opens the chat a send from the start goes into, in <paramref name="workspaceId"/>'s folder or with none: its id, or null and the reason.</summary>
    Task<(string? SessionId, string? Notice)> OpenAsync(string? workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Sends <paramref name="text"/> as the first message of <paramref name="sessionId"/>, through its conversation once it is open: false
    /// when it was not taken (refused, or the chat was left first), so that the words can be given back.
    /// </summary>
    Task<bool> SendAsync(string sessionId, string text, CancellationToken cancellationToken, string? picture = null);
}
