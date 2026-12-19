using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Connections → GitHub: the token the github tool sends to GitHub (plan revision 114, C13), kept in the vault as the secret
/// <c>provider/github</c>. With a token: "Connected", Replace and Remove; without: Add token with its field in place and where to find one.
/// A token typed here is read once, sent in <c>secret.set</c>, its bytes cleared; the page holds only whether one is kept.
/// </summary>
public sealed partial class GitHubViewModel : SettingsPageModel
{
    private int _revision;

    /// <summary>Refresh the account after a token write, including replacement of an existing token.</summary>
    public event EventHandler? TokenChanged;

    private const string Kind = "provider";
    private const string Name = "github";

    public GitHubViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>GitHub's page of personal access tokens.</summary>
    public static Uri TokenPage { get; } = new("https://github.com/settings/tokens");

    /// <summary>What the token is used for, in plain words.</summary>
    public static string Lead =>
        "Paste a token you made on GitHub. What models may do with it is set on the GitHub page of Settings, as for any other way to connect.";

    /// <summary>How to make a token that is enough, in plain words.</summary>
    public static string Help =>
        "A fine-grained token limited to the repositories you choose is enough. It is kept in Windows' credential vault and never shown again. Sessions you start after saving it can use it.";

    /// <summary>Whether the vault holds a token.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateLine))]
    public partial bool Present { get; private set; }

    /// <summary>The first characters of the token's fingerprint, to tell two tokens apart; null when none is kept.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateLine))]
    public partial string? Fingerprint { get; private set; }

    /// <summary>Whether the token's field is open in place.</summary>
    [ObservableProperty]
    public partial bool IsAdding { get; set; }

    /// <summary>Whether a change is on its way.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; private set; }

    /// <summary>The quiet line under GitHub's name.</summary>
    public string StateLine => Present ? "Connected" : "Not connected";

    /// <summary>Why this window changes nothing here, in plain words; empty for the owner's.</summary>
    public string ReadOnlyWords => CanChange ? string.Empty : "Only the owner's window can add, replace or remove the token. This window shows whether one is kept.";

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        int revision = Interlocked.Increment(ref _revision);
        SecretStatusBody status = await Calls.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretStatus, new SecretRefBody(Kind, Name), cancellationToken).ConfigureAwait(false);
        Ui.Post(() =>
        {
            if (revision == Volatile.Read(ref _revision))
            {
                Take(status);
            }
        });
        return false;
    }

    /// <summary>Opens the token's field in place, or closes it.</summary>
    public void Toggle()
    {
        if (!CanChange)
        {
            return;
        }

        IsAdding = !IsAdding;
        ClearNote();
    }

    /// <summary>Sends <paramref name="token"/>, without the spaces and line breaks a paste may bring, as GitHub's token.</summary>
    /// <returns>Whether the Host kept it.</returns>
    public async Task<bool> SaveAsync(string token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (!CanChange || IsBusy)
        {
            return false;
        }

        string trimmed = token.Trim();
        if (trimmed.Length < SecretsViewModel.MinLength)
        {
            Note = trimmed.Length == 0 ? "Paste a token first." : $"A token is at least {SecretsViewModel.MinLength} characters. Nothing was saved.";
            return false;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(trimmed);
        Ui.Post(() => IsBusy = true);
        try
        {
            bool kept = await SaveAsync(
                async () =>
                {
                    SecretStatusBody status = await Calls.CallAsync<SecretSetBody, SecretStatusBody>(UiMethods.SecretSet, new SecretSetBody(Kind, Name, bytes) { CheckGitHub = true }, cancellationToken).ConfigureAwait(false);
                    Ui.Post(() =>
                    {
                        IsAdding = false;
                        Written(status);
                    });
                },
                "Saved. Sessions you start from now on can use GitHub.").ConfigureAwait(false);
            return kept;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Ui.Post(() => IsBusy = false);
        }
    }

    /// <summary>Asks the Host to remove the token; the Host asks the owner first.</summary>
    public async Task RemoveAsync(CancellationToken cancellationToken)
    {
        if (!CanChange || IsBusy)
        {
            return;
        }

        Ui.Post(() => IsBusy = true);
        try
        {
            _ = await SaveAsync(
                async () =>
                {
                    SecretStatusBody status = await Calls.CallAsync<SecretRefBody, SecretStatusBody>(UiMethods.SecretDelete, new SecretRefBody(Kind, Name), cancellationToken).ConfigureAwait(false);
                    Ui.Post(() => Written(status));
                },
                "Removed. Sessions you start from now on cannot use GitHub.").ConfigureAwait(false);
        }
        finally
        {
            Ui.Post(() => IsBusy = false);
        }
    }

    /// <summary>Only after the Host has removed its own credentials on disconnect.</summary>
    public void Disconnected()
    {
        Interlocked.Increment(ref _revision);
        IsAdding = false;
        ClearNote();
        Take(new SecretStatusBody(Kind, Name, Present: false));
    }

    private void Written(SecretStatusBody status)
    {
        Interlocked.Increment(ref _revision);
        Take(status);
        TokenChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Take(SecretStatusBody status)
    {
        Present = status.Present;
        Fingerprint = status.Present ? status.Fingerprint8 : null;
    }
}
