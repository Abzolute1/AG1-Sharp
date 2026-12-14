using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Hosting;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The Secrets page (P6.4 contract 5; plan revision 90, design notes C35): the keys the Host can keep,
/// each "Set · fingerprint" or "Not set". A value typed here goes to the Host once, in <c>secret.set</c>, and the page keeps
/// nothing of it: its bytes are cleared once sent, and the box that held it is cleared by the window.
/// </summary>
public sealed class SecretsViewModel
{
    /// <summary>The fewest characters a key has; the Host refuses a shorter one, as it could not be redacted.</summary>
    public const int MinLength = 8;

    private readonly HostConnection _connection;
    private readonly IUiDispatcher _ui;

    public SecretsViewModel(HostConnection connection, IUiDispatcher ui)
    {
        _connection = connection;
        _ui = ui;
    }

    /// <summary>Where keys are kept and what the page shows of them, stated once.</summary>
    public static string Explanation =>
        "The background service keeps keys in Windows Credential Manager, for your Windows account on this PC. A key is sent to the background service once and is never shown again: this page shows only whether one is set, and a fingerprint to tell two keys apart.";

    /// <summary>The Anthropic profile's key.</summary>
    public SecretEntry Anthropic { get; } = new("provider", "anthropic", "Anthropic API key");

    /// <summary>
    /// The token the <c>github</c> tool sends to GitHub's API (plan revision 114, design notes C13). A session is
    /// offered the tool only while it is set.
    /// </summary>
    public SecretEntry GitHub { get; } = new("provider", "github", "GitHub token");

    /// <summary>Every entry, in the page's order.</summary>
    public IReadOnlyList<SecretEntry> Entries => [Anthropic, GitHub];

    /// <summary>The entry that holds the key of the profile <paramref name="profileId"/>, if the page has one.</summary>
    public SecretEntry? EntryFor(string profileId) =>
        Entries.FirstOrDefault(entry => string.Equals(entry.Kind, "provider", StringComparison.Ordinal) && string.Equals(entry.Name, profileId, StringComparison.Ordinal));

    /// <summary>Reads each entry's status from the Host.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        foreach (SecretEntry entry in Entries)
        {
            SecretStatusBody status = await _connection.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, new SecretRefBody(entry.Kind, entry.Name), cancellationToken).ConfigureAwait(false);
            _ui.Post(() => entry.Show(status));
        }
    }

    /// <summary>
    /// Sends <paramref name="value"/>, without the spaces and line breaks a paste may bring around it, as the entry's new value.
    /// </summary>
    /// <returns>Whether the Host stored it; when not, the entry's note says why.</returns>
    public async Task<bool> SaveAsync(SecretEntry entry, string value, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(value);
        string trimmed = value.Trim();
        if (trimmed.Length < MinLength)
        {
            _ui.Post(() => entry.Note = trimmed.Length == 0 ? "Paste a key first." : $"A key is at least {MinLength} characters; nothing was saved.");
            return false;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(trimmed);
        _ui.Post(() => Busy(entry, true, string.Empty));
        string note;
        bool saved = false;
        try
        {
            SecretStatusBody status = await _connection.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody(entry.Kind, entry.Name, bytes), cancellationToken).ConfigureAwait(false);
            _ui.Post(() => entry.Show(status));
            note = "Saved. The background service uses it from the next request.";
            saved = true;
        }
        catch (HostCallException refused)
        {
            note = "Nothing was saved: " + refused.Message;
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException)
        {
            note = "The key could not be sent: " + ended.Message;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }

        _ui.Post(() => Busy(entry, false, note));
        return saved;
    }

    /// <summary>Asks the Host to remove the entry's value.</summary>
    public async Task RemoveAsync(SecretEntry entry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _ui.Post(() => Busy(entry, true, string.Empty));
        string note;
        try
        {
            SecretStatusBody status = await _connection.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, new SecretRefBody(entry.Kind, entry.Name), cancellationToken).ConfigureAwait(false);
            _ui.Post(() => entry.Show(status));
            note = "Removed. A request that needs this key now fails until a new one is saved.";
        }
        catch (HostCallException refused)
        {
            note = "Nothing changed: " + refused.Message;
        }
        catch (Exception ended) when (ended is IOException or ObjectDisposedException or OperationCanceledException)
        {
            note = "The removal could not be sent: " + ended.Message;
        }

        _ui.Post(() => Busy(entry, false, note));
    }

    private static void Busy(SecretEntry entry, bool busy, string note)
    {
        entry.IsBusy = busy;
        entry.Note = note;
    }
}
