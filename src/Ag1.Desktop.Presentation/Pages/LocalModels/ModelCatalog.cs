using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// "Download a model" (LocalModels-v11): the short recommended list, each model with its size, whether it fits this PC before anything
/// is fetched, and its licence; and a field for a Hugging Face repository or a link, whose GGUF files are listed the same way. Nothing is
/// fetched until the owner presses Download on one; the download then shows in the page's Downloading section.
/// </summary>
public sealed partial class ModelCatalog : ObservableObject
{
    private readonly ISettingsCalls _calls;
    private readonly IUiDispatcher _ui;
    private readonly Action<DownloadBody> _started;
    private readonly Dictionary<string, CatalogRow> _downloads = new(StringComparer.Ordinal);
    private long _reference;
    private bool _recommendationsPending;
    private bool _lookupPending;

    public ModelCatalog(ISettingsCalls calls, IUiDispatcher ui, Action<DownloadBody> started)
    {
        (_calls, _ui, _started) = (calls, ui, started);
    }

    /// <summary>Whether the list is open under the page's title.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether the list or a repository is being read.</summary>
    [ObservableProperty]
    public partial bool IsReading { get; set; }

    /// <summary>The folder a download goes into.</summary>
    [ObservableProperty]
    public partial string Folder { get; private set; } = string.Empty;

    /// <summary>What the reference field holds.</summary>
    [ObservableProperty]
    public partial string Reference { get; set; } = string.Empty;

    /// <summary>What became of the last reading or download, in plain words; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    /// <summary>The repository named, once read; empty before.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResolved))]
    public partial string Repository { get; private set; } = string.Empty;

    /// <summary>Whether a problem shows.</summary>
    public bool HasProblem => Problem.Length > 0;

    /// <summary>Whether a named repository's files show.</summary>
    public bool HasResolved => Repository.Length > 0;

    /// <summary>The recommended models.</summary>
    public ObservableCollection<CatalogRow> Recommended { get; } = [];

    /// <summary>The files of the repository named.</summary>
    public ObservableCollection<CatalogRow> Resolved { get; } = [];

    /// <summary>Opens the list and reads it, or closes it.</summary>
    public async Task ToggleAsync(CancellationToken cancellationToken)
    {
        IsOpen = !IsOpen;
        if (!IsOpen || Recommended.Count > 0 || _recommendationsPending)
        {
            return;
        }

        _recommendationsPending = true;
        IsReading = true;
        Problem = string.Empty;
        try
        {
            HuggingFaceCatalogBody catalog = await _calls.CallAsync<EmptyBody, HuggingFaceCatalogBody>(LocalMethods.HuggingFaceCatalog, new EmptyBody(), cancellationToken).ConfigureAwait(false);
            _ui.Post(() =>
            {
                Folder = catalog.Folder;
                Recommended.Clear();
                foreach (HuggingFaceModelBody model in catalog.Models)
                {
                    Recommended.Add(RowFor(model));
                }
            });
        }
        catch (HostCallException refused)
        {
            _ui.Post(() => Problem = SettingsPageModel.Plain(refused));
        }
        finally
        {
            _ui.Post(() =>
            {
                _recommendationsPending = false;
                IsReading = _lookupPending;
            });
        }
    }

    /// <summary>Reads the repository or file the owner named, and lists its GGUF files with their fit.</summary>
    public async Task ResolveAsync(CancellationToken cancellationToken)
    {
        if (!_calls.IsOwner)
        {
            return;
        }

        ClearFiles();
        long request = _reference;
        string reference = Reference.Trim();
        if (reference.Length == 0)
        {
            Problem = "Paste a Hugging Face link, or a repository name such as Qwen/Qwen3-8B-GGUF.";
            return;
        }

        _lookupPending = true;
        (IsReading, Problem) = (true, string.Empty);
        try
        {
            HuggingFaceResolvedBody resolved = await _calls.CallAsync<HuggingFaceRefBody, HuggingFaceResolvedBody>(LocalMethods.HuggingFaceResolve, new HuggingFaceRefBody(reference), cancellationToken).ConfigureAwait(false);
            _ui.Post(() =>
            {
                if (request != _reference)
                {
                    return;
                }

                Repository = resolved.Repository + (resolved.Licence is { } licence ? " · Licence: " + licence : string.Empty);
                Resolved.Clear();
                foreach (HuggingFaceModelBody file in resolved.Files)
                {
                    Resolved.Add(RowFor(file));
                }

                if (resolved.Files.Count == 0)
                {
                    Problem = "That repository holds no GGUF model file.";
                }
            });
        }
        catch (HostCallException refused)
        {
            _ui.Post(() =>
            {
                if (request == _reference)
                {
                    Problem = SettingsPageModel.Plain(refused);
                }
            });
        }
        finally
        {
            _ui.Post(() =>
            {
                if (request == _reference)
                {
                    _lookupPending = false;
                    IsReading = _recommendationsPending;
                }
            });
        }
    }

    /// <summary>Starts the download of <paramref name="row"/>: a recommended model by its id, a named file by its reference.</summary>
    public async Task DownloadAsync(CatalogRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        bool recommended = Recommended.Contains(row);
        if (!_calls.IsOwner || !row.CanDownload || (!recommended && !Resolved.Contains(row)))
        {
            return;
        }

        (row.IsStarted, Problem) = (true, string.Empty);
        var body = new HuggingFaceDownloadBody(CatalogId: recommended ? row.Body.Id : null, Reference: recommended ? null : row.Body.Repository + "/" + row.Body.File);
        try
        {
            DownloadBody started = await _calls.CallAsync<HuggingFaceDownloadBody, DownloadBody>(LocalMethods.HuggingFaceDownload, body, cancellationToken).ConfigureAwait(false);
            _ui.Post(() =>
            {
                _downloads[started.Id] = row;
                _started(started);
            });
        }
        catch (OperationCanceledException)
        {
            _ui.Post(() => row.IsStarted = false);
            throw;
        }
        catch (HostCallException refused)
        {
            _ui.Post(() => (row.IsStarted, Problem) = (false, SettingsPageModel.Plain(refused)));
        }
    }

    partial void OnReferenceChanged(string value) => ClearFiles();

    private void ClearFiles()
    {
        _reference++;
        _lookupPending = false;
        IsReading = _recommendationsPending;
        Repository = string.Empty;
        Problem = string.Empty;
        if (Resolved.Count != 0)
        {
            Resolved.Clear();
        }
    }

    private CatalogRow RowFor(HuggingFaceModelBody file) =>
        _downloads.Values.FirstOrDefault(row => string.Equals(file.Repository, row.Body.Repository, StringComparison.Ordinal)
            && string.Equals(file.File, row.Body.File, StringComparison.Ordinal)) ?? new CatalogRow(file);

    internal void Completed(string id)
    {
        if (_downloads.Remove(id, out CatalogRow? row))
        {
            row.InLibrary = true;
            row.IsStarted = false;
        }
    }

    internal void Sync(ObservableCollection<DownloadRow> downloads)
    {
        foreach ((string id, CatalogRow row) in _downloads.ToList())
        {
            if (!downloads.Any(active => string.Equals(active.Id, id, StringComparison.Ordinal)))
            {
                row.IsStarted = false;
                _downloads.Remove(id);
            }
        }
    }
}
