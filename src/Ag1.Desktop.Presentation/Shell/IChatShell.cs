using System.ComponentModel;
using Ag1.Desktop.Presentation.Conversation;

namespace Ag1.Desktop.Presentation.Shell;

/// <summary>What <see cref="ShellChatOpening"/> needs of the shell (<see cref="ShellViewModel"/>): New session's call, and the session it opens.</summary>
public interface IChatShell : INotifyPropertyChanged
{
    /// <summary>What the Host answered to the shell's own requests; null when nothing.</summary>
    string? Notice { get; }

    /// <summary>The selected session's conversation; null when no session is selected.</summary>
    ConversationViewModel? Conversation { get; }

    /// <summary>The session the user selected, if any.</summary>
    SessionItem? SelectedSession { get; }

    /// <summary>Starts a session in <paramref name="workspaceId"/>, or a chat with no folder, and selects it: its id, or null when refused.</summary>
    Task<string?> NewSessionAsync(string? workspaceId, CancellationToken cancellationToken);
}
