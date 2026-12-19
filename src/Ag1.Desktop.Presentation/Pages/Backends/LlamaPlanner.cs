using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// "Download llama.cpp" (Models → Backends), opened in place: which build would be fetched for this PC and why, the tested one by
/// default and GitHub's newest only when the owner chooses it (only then is GitHub asked), the files and their size together; then the
/// download, on Download only, which shows in the page's Downloading section.
/// </summary>
public sealed partial class LlamaPlanner : ObservableObject
{
    private readonly ISettingsCalls _calls;
    private readonly IUiDispatcher _ui;
    private readonly Action<DownloadBody> _started;
    private long _lookup;

    public LlamaPlanner(ISettingsCalls calls, IUiDispatcher ui, Action<DownloadBody> started)
    {
        (_calls, _ui, _started) = (calls, ui, started);
    }

    /// <summary>Whether the plan is open under the page's title.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether a plan is being read.</summary>
    [ObservableProperty]
    public partial bool IsReading { get; private set; }

    /// <summary>Whether GitHub's newest build is chosen rather than the tested one.</summary>
    [ObservableProperty]
    public partial bool Latest { get; private set; }

    /// <summary>The plan read last; null before one is read, or when reading it failed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlan), nameof(Build), nameof(Tested), nameof(Reason), nameof(Files), nameof(Size))]
    public partial LlamaPlanBody? Plan { get; private set; }

    /// <summary>Why the plan could not be read or the download not started, in plain words; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; private set; } = string.Empty;

    /// <summary>Whether the download is on its way to the Host.</summary>
    [ObservableProperty]
    public partial bool IsStarting { get; private set; }

    /// <summary>Whether a plan shows.</summary>
    public bool HasPlan => Plan is not null;

    /// <summary>Whether a problem shows.</summary>
    public bool HasProblem => Problem.Length > 0;

    /// <summary>"llama.cpp b12606 · CUDA 12".</summary>
    public string Build => Plan is { } plan ? "llama.cpp " + plan.Tag + " · " + plan.Flavour : string.Empty;

    /// <summary>Whether it is the build tested with this release, in words.</summary>
    public string Tested => Plan switch
    {
        null => string.Empty,
        { Tested: true } => "The build tested with this release of AG1 Sharp",
        _ => "GitHub's newest build, not yet tested with this release of AG1 Sharp",
    };

    /// <summary>Why that flavour, in the Host's one line.</summary>
    public string Reason => Plan?.Reason ?? string.Empty;

    /// <summary>The files it fetches.</summary>
    public IReadOnlyList<string> Files => Plan?.Files ?? [];

    /// <summary>Their size together: "598 MB to download".</summary>
    public string Size => Plan is { } plan ? Measures.Size(plan.Bytes) + " to download" : string.Empty;

    /// <summary>What a download never does, said under its button.</summary>
    public static string Promise => "Your models keep their saved settings and the backend each is pinned to. If your own build is the default, it stays the default.";

    /// <summary>Opens the plan and reads the tested build's, or closes it.</summary>
    public Task ToggleAsync(CancellationToken cancellationToken)
    {
        IsOpen = !IsOpen;
        if (!IsOpen)
        {
            return Task.CompletedTask;
        }

        Problem = string.Empty;
        return Plan is not null && Plan.Tested == !Latest ? Task.CompletedTask : ReadAsync(cancellationToken);
    }

    /// <summary>Chooses the tested build or GitHub's newest and reads its plan; GitHub is asked only for the newest.</summary>
    public Task ChooseAsync(bool latest, CancellationToken cancellationToken)
    {
        if (latest == Latest && Plan is not null)
        {
            return Task.CompletedTask;
        }

        Latest = latest;
        return ReadAsync(cancellationToken);
    }

    /// <summary>Starts the download of the chosen build; the plan closes and the download shows with the others.</summary>
    public async Task DownloadAsync(CancellationToken cancellationToken)
    {
        if (!_calls.IsOwner || Plan is null || IsStarting || IsReading)
        {
            return;
        }

        (IsStarting, Problem) = (true, string.Empty);
        try
        {
            DownloadBody started = await _calls.CallAsync<LlamaRequestBody, DownloadBody>(LocalMethods.LlamaDownload, new LlamaRequestBody(Latest), cancellationToken).ConfigureAwait(false);
            _ui.Post(() =>
            {
                IsOpen = false;
                _started(started);
            });
        }
        catch (HostCallException refused)
        {
            _ui.Post(() => Problem = SettingsPageModel.Plain(refused));
        }
        finally
        {
            _ui.Post(() => IsStarting = false);
        }
    }

    private async Task ReadAsync(CancellationToken cancellationToken)
    {
        long request = ++_lookup;
        bool latest = Latest;
        (IsReading, Problem, Plan) = (true, string.Empty, null);
        try
        {
            LlamaPlanBody plan = await _calls.CallAsync<LlamaRequestBody, LlamaPlanBody>(LocalMethods.LlamaPlan, new LlamaRequestBody(latest), cancellationToken).ConfigureAwait(false);
            _ui.Post(() =>
            {
                if (request == _lookup)
                {
                    Plan = plan;
                }
            });
        }
        catch (HostCallException refused)
        {
            _ui.Post(() =>
            {
                if (request == _lookup)
                {
                    Problem = latest
                        ? "GitHub's newest build could not be looked up. " + SettingsPageModel.Plain(refused) + " The tested build can still be downloaded."
                        : SettingsPageModel.Plain(refused);
                }
            });
        }
        finally
        {
            _ui.Post(() =>
            {
                if (request == _lookup)
                {
                    IsReading = false;
                }
            });
        }
    }
}
