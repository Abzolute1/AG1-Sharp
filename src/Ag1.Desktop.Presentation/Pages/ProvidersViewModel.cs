using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// The providers of the Models section (v11, stage D; Settings-v11), over the <see cref="IProviderDirectory"/> seam: each provider a
/// row, "Add key" opening one field in place, Save sending the key once. A key is never kept here: <see cref="SaveAsync"/> takes it,
/// trims it, sends it and lets go of it, and the row then shows only "Connected" and the models. The section says what the Host cannot
/// do yet rather than offer it.
/// </summary>
public sealed partial class ProvidersViewModel : ObservableObject
{
    private readonly IProviderDirectory _directory;
    private readonly IUiDispatcher _ui;

    public ProvidersViewModel(IProviderDirectory directory, IUiDispatcher ui)
    {
        _directory = directory;
        _ui = ui;
    }

    /// <summary>The providers, the ones the Host can use first, those coming after.</summary>
    public ObservableCollection<ProviderRow> Rows { get; } = [];

    /// <summary>The providers with a key kept: the page's "Connected".</summary>
    public ObservableCollection<ProviderRow> ConnectedRows { get; } = [];

    /// <summary>The others: the page's "Add a provider".</summary>
    public ObservableCollection<ProviderRow> OtherRows { get; } = [];

    /// <summary>Whether any provider is connected.</summary>
    public bool HasConnected => ConnectedRows.Count > 0;

    /// <summary>What this Host can do with providers.</summary>
    public ProviderAbilities Abilities => _directory.Abilities;

    /// <summary>Why the list could not be read; empty otherwise.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = string.Empty;

    /// <summary>What the key's field says under it: how the key is checked or confirmed before it is kept.</summary>
    public string KeyHint(ProviderRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Abilities.ChecksKeys
            ? "Paste your key. It's checked with " + row.Name + " before saving, which costs nothing."
            : Abilities.AsksToKeep ? "Paste your key. The background service asks you to confirm once before it keeps it." : "Paste your key.";
    }

    /// <summary>The line at the section's foot, about where keys are kept.</summary>
    public static string KeysLine => "Keys stay in Windows' credential vault. They're never shown again and never reach a model.";

    /// <summary>What the section says when the Host does not list providers itself; empty when it does.</summary>
    public string ListNote => Abilities.ListsProviders ? string.Empty : "This Host keeps a key for Anthropic only. The others are coming.";

    /// <summary>Reads the providers from the Host.</summary>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<ProviderInfo> listed = await _directory.ListAsync(cancellationToken).ConfigureAwait(false);
            _ui.Post(() => Show(listed));
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException)
        {
            _ui.Post(() => Problem = "The providers could not be read: " + failed.Message);
        }
    }

    /// <summary>A successful key or endpoint change can replace the roster even if the provider row stays connected.</summary>
    public event EventHandler? RosterChanged;

    private async Task ReloadAfterChangeAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        _ui.Post(() => RosterChanged?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Opens <paramref name="row"/>'s key field, and closes any other.</summary>
    public void Open(ProviderRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        foreach (ProviderRow other in Rows)
        {
            other.IsOpen = ReferenceEquals(other, row) && !row.IsComing && row.CanChange;
        }
    }

    /// <summary>Closes every key field.</summary>
    public void CloseAll()
    {
        foreach (ProviderRow row in Rows)
        {
            row.IsOpen = false;
        }
    }

    /// <summary>
    /// Sends <paramref name="key"/>, without the spaces a paste may bring around it, as <paramref name="row"/>'s key, once. On success the
    /// field closes and the row is read again; otherwise it stays open with the Host's or the provider's words.
    /// </summary>
    /// <returns>Whether the Host kept it.</returns>
    public async Task<bool> SaveAsync(ProviderRow row, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(key);
        if (!CanChange || row.IsBusy)
        {
            return false;
        }

        string trimmed = key.Trim();
        if (trimmed.Length < SecretsViewModel.MinLength)
        {
            _ui.Post(() => row.Note = trimmed.Length == 0 ? "Paste a key first." : $"A key is at least {SecretsViewModel.MinLength} characters; nothing was saved.");
            return false;
        }

        _ui.Post(() => (row.IsBusy, row.Note) = (true, string.Empty));
        ProviderAnswer answer = await Answer(() => _directory.SetKeyAsync(row.Id, trimmed, cancellationToken)).ConfigureAwait(false);
        _ui.Post(() =>
        {
            row.IsBusy = false;
            row.Note = answer.Ok ? answer.Words : "Not saved: " + answer.Words;
            row.IsOpen = !answer.Ok;
        });
        if (answer.Ok)
        {
            await ReloadAfterChangeAsync(cancellationToken).ConfigureAwait(false);
        }

        return answer.Ok;
    }

    /// <summary>Whether this window may add or remove a key: the owner's.</summary>
    public bool CanChange => _directory.CanChange;

    /// <summary>Whether "Another provider" is open: the other catalog providers and the owner's own address.</summary>
    [ObservableProperty]
    public partial bool OthersOpen { get; set; }

    /// <summary>Match the complete API root. Different paths on one host can serve different accounts.</summary>
    public ProviderRow? ServerAt(string address)
    {
        if (ProviderFacts.ReadAddress(address).Address is not { } url)
        {
            return null;
        }

        string root = url.AbsoluteUri.TrimEnd('/');
        return ConnectedRows.FirstOrDefault(row => row.Info.NeedsAddress &&
            string.Equals(row.Info.ServerUrl?.AbsoluteUri.TrimEnd('/'), root, StringComparison.Ordinal));
    }

    /// <summary>What became of the last address set up, in plain words; empty otherwise.</summary>
    [ObservableProperty]
    public partial string AddressNote { get; private set; } = string.Empty;

    private const string AddressChanged = "The address changed. Paste the API key again if this server needs one.";

    public void ClearAddressNote()
    {
        if (!AddressBusy)
        {
            AddressNote = string.Empty;
        }
    }

    /// <summary>Do not carry a draft key over to a different endpoint.</summary>
    public void AddressEdited(bool keyCleared)
    {
        if (keyCleared)
        {
            AddressNote = AddressChanged;
        }
        else if (!AddressBusy && !string.Equals(AddressNote, AddressChanged, StringComparison.Ordinal))
        {
            AddressNote = string.Empty;
        }
    }

    /// <summary>Whether an address is being checked.</summary>
    [ObservableProperty]
    public partial bool AddressBusy { get; private set; }

    /// <summary>The providers not connected that stand on their own under "Add a provider".</summary>
    public IEnumerable<ProviderRow> MainToAdd => OtherRows.Where(static row => ProviderFacts.IsMain(row.Id));

    /// <summary>The providers not connected under "Another provider"; the owner's own address is set up there too.</summary>
    public IEnumerable<ProviderRow> OthersToAdd => OtherRows.Where(static row => !ProviderFacts.IsMain(row.Id) && !row.Info.NeedsAddress);

    /// <summary>
    /// Sets up the owner's own OpenAI-compatible server at <paramref name="address"/> with <paramref name="key"/> (empty when it takes
    /// none): the address is checked here first and said plainly when it is not one; the Host checks the server before keeping it.
    /// </summary>
    /// <returns>Whether the Host kept it.</returns>
    public Task<bool> SaveAddressAsync(string address, string key, CancellationToken cancellationToken) =>
        SaveAddressAsync(address, key, null, cancellationToken);

    public async Task<bool> SaveAddressAsync(string address, string key, string? confirmed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!CanChange || AddressBusy)
        {
            return false;
        }

        (Uri? read, string problem) = ProviderFacts.ReadAddress(address);
        if (read is null)
        {
            _ui.Post(() => AddressNote = problem);
            return false;
        }

        if (!string.Equals(ServerAt(address)?.Id, confirmed, StringComparison.Ordinal))
        {
            _ui.Post(() => AddressNote = "The saved server changed. Review the address and try again.");
            return false;
        }

        _ui.Post(() => (AddressBusy, AddressNote) = (true, string.Empty));
        ProviderAnswer answer = await Answer(() => _directory.SetAddressAsync(read, key.Trim(), confirmed, cancellationToken)).ConfigureAwait(false);
        _ui.Post(() => (AddressBusy, AddressNote) = (false, answer.Ok ? "Added. Its models are in the model menu." : "Not added: " + answer.Words));
        if (answer.Ok)
        {
            await ReloadAfterChangeAsync(cancellationToken).ConfigureAwait(false);
        }

        return answer.Ok;
    }

    /// <summary>Removes <paramref name="row"/>'s key, then reads the providers again.</summary>
    public Task RemoveAsync(ProviderRow row, CancellationToken cancellationToken) => RunAsync(row, "Not removed: ", () => _directory.RemoveKeyAsync(row.Id, cancellationToken), cancellationToken);

    /// <summary>Checks <paramref name="row"/>'s key with its provider again, then reads the providers again.</summary>
    public Task CheckAsync(ProviderRow row, CancellationToken cancellationToken) => RunAsync(row, "Not checked: ", () => _directory.CheckAsync(row.Id, cancellationToken), cancellationToken);

    /// <summary>Shows what the Host listed: the providers it can use first, in its order, then those coming.</summary>
    public void Show(IReadOnlyList<ProviderInfo> listed)
    {
        ArgumentNullException.ThrowIfNull(listed);
        Problem = string.Empty;
        // A model server found on this PC is the section's "On this PC", read from the profiles; the rows are the providers.
        ProviderInfo[] providers = [.. listed.Where(static info => !info.Local)];
        IEnumerable<ProviderInfo> ordered = providers.Where(static info => info.Support != ProviderSupport.Planned).Concat(providers.Where(static info => info.Support == ProviderSupport.Planned));
        int at = 0;
        foreach (ProviderInfo info in ordered)
        {
            if (Rows.FirstOrDefault(row => string.Equals(row.Id, info.Id, StringComparison.Ordinal)) is { } kept)
            {
                kept.Info = info;
                kept.Checks = Abilities.Checks;
                Rows.Move(Rows.IndexOf(kept), at);
            }
            else
            {
                var row = new ProviderRow(info) { CanChange = _directory.CanChange, Checks = Abilities.Checks, Mark = ProviderFacts.MarkOf(info.Id) };
                row.Hint = KeyHint(row);
                Rows.Insert(at, row);
            }

            at++;
        }

        while (Rows.Count > at)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        Split(ConnectedRows, static row => row.Info.Connected);
        Split(OtherRows, static row => !row.Info.Connected);
        OnPropertyChanged(nameof(ListNote));
        OnPropertyChanged(nameof(HasConnected));
        OnPropertyChanged(nameof(MainToAdd));
        OnPropertyChanged(nameof(OthersToAdd));
    }

    /// <summary>Makes <paramref name="part"/> hold the rows that <paramref name="holds"/> is true of, in the rows' order, the same objects.</summary>
    private void Split(ObservableCollection<ProviderRow> part, Func<ProviderRow, bool> holds)
    {
        ProviderRow[] wanted = [.. Rows.Where(holds)];
        if (!wanted.SequenceEqual(part))
        {
            part.Clear();
            foreach (ProviderRow row in wanted)
            {
                part.Add(row);
            }
        }
    }

    private static async Task<ProviderAnswer> Answer(Func<Task<ProviderAnswer>> send)
    {
        try
        {
            return await send().ConfigureAwait(false);
        }
        catch (Exception failed) when (failed is HostCallException or IOException or ObjectDisposedException or OperationCanceledException)
        {
            return new ProviderAnswer(false, failed.Message);
        }
    }

    private async Task RunAsync(ProviderRow row, string failed, Func<Task<ProviderAnswer>> send, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        _ui.Post(() => (row.IsBusy, row.Note) = (true, string.Empty));
        ProviderAnswer answer = await Answer(send).ConfigureAwait(false);
        _ui.Post(() => (row.IsBusy, row.Note) = (false, answer.Ok ? answer.Words : failed + answer.Words));
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        if (answer.Ok)
        {
            _ui.Post(() => RosterChanged?.Invoke(this, EventArgs.Empty));
        }
    }
}
