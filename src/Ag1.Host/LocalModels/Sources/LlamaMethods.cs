using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Host.LocalModels.Downloads;

namespace Ag1.Host.LocalModels.Sources;

/// <summary>
/// <c>llamacpp.plan</c> and <c>llamacpp.download</c> (owner's decisions of 2026-12-03): the tested build by default, the newest on the
/// owner's word; the files for this PC and why; then a download that unpacks into a new backend. Only on the owner's click.
/// </summary>
internal sealed class LlamaMethods(LlamaReleases releases, MachineSource machine, DownloadEngine engine, Architecture osArchitecture)
{
    private readonly bool _arm = osArchitecture == Architecture.Arm64;

    /// <summary>How much more room than the archives an unpacked build is given.</summary>
    public const int UnpackFactor = 3;

    /// <summary>What would be downloaded for this PC, and why.</summary>
    public async Task<LlamaPlanBody> PlanAsync(LlamaRequestBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        (LlamaRelease release, bool tested) = await ReleaseAsync(request.Latest, cancellationToken).ConfigureAwait(false);
        (IReadOnlyList<LlamaAsset> assets, string flavour, string reason) = LlamaChoice.Choose(release, machine.Facts, _arm);
        return new LlamaPlanBody(release.Tag, tested, flavour, reason, [.. assets.Select(static asset => asset.Name)], assets.Sum(static asset => asset.Bytes));
    }

    /// <summary>Starts the download of the build for this PC into a new backend.</summary>
    public async Task<DownloadBody> DownloadAsync(LlamaRequestBody request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        (LlamaRelease release, bool tested) = await ReleaseAsync(request.Latest, cancellationToken).ConfigureAwait(false);
        (IReadOnlyList<LlamaAsset> assets, string flavour, string reason) = LlamaChoice.Choose(release, machine.Facts, _arm);
        string staging = Path.Combine(engine.Staging, $"llama.cpp-{release.Tag}-{flavour.Replace(' ', '-').ToLowerInvariant()}");
        var details = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tag"] = release.Tag,
            ["flavour"] = flavour,
            ["reason"] = reason,
            ["tested"] = tested ? "yes" : "no",
        };
        if (request.Name is { Length: > 0 } name)
        {
            details["name"] = name;
        }

        if (request.Description is { Length: > 0 } description)
        {
            details["description"] = description;
        }

        DownloadFile[] files = [.. assets.Select(asset => new DownloadFile(LlamaReleases.Url(release.Tag, asset.Name), asset.Name, Path.Combine(staging, asset.Name), asset.Bytes, asset.Sha256))];
        return engine.Start(new DownloadRecord(
            string.Empty,
            LlamaFinisher.Kind,
            $"llama.cpp {release.Tag} ({flavour})",
            LlamaFinisher.Kind,
            DownloadStages.Resolving,
            files,
            LlamaReleases.Hosts,
            files.Sum(static file => file.Bytes ?? 0) * UnpackFactor,
            details,
            default));
    }

    private async Task<(LlamaRelease Release, bool Tested)> ReleaseAsync(bool latest, CancellationToken cancellationToken) =>
        latest ? (await releases.LatestAsync(cancellationToken).ConfigureAwait(false), false) : (LlamaReleases.Tested, true);
}
