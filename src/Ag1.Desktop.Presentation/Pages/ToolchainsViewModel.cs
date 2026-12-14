using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Folders and tools → Toolchains (audit C4): the standard installs <c>toolchain.detect</c> finds, each with Allow, and those allowed with
/// Remove, through <c>toolchain.grant</c> and <c>toolchain.revoke</c>. The Host asks the owner in the approval sheet, showing exactly
/// which folders every contained process may then read and run; a refusal is said in its words. Nothing here grants anything.
/// </summary>
public sealed class ToolchainsViewModel : SettingsPageModel
{
    public ToolchainsViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>What a toolchain is here, in plain words.</summary>
    public static string Lead =>
        "Compilers and package caches the agent's commands may read and run, such as the .NET SDK or Node.js. AG1 Sharp asks you before it allows one.";

    /// <summary>The toolchains found or allowed.</summary>
    public ObservableCollection<ToolchainRow> Rows { get; } = [];

    /// <summary>Why this window changes nothing here, in plain words; empty for the owner's.</summary>
    public string ReadOnlyWords => CanChange ? string.Empty : "Only the owner's window can allow or remove a toolchain. This window shows them.";

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        ToolchainDetectBody detected = await Calls.CallAsync<EmptyBody, ToolchainDetectBody>(UiMethods.ToolchainDetect, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        ToolchainListBody listed = await Calls.CallAsync<EmptyBody, ToolchainListBody>(UiMethods.ToolchainList, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<ToolchainRow> rows = ToolchainRow.Of(detected, listed, CanChange);
        Ui.Post(() => Show(rows));
        return rows.Count == 0;
    }

    /// <summary>Asks the Host to allow or remove <paramref name="row"/>; it returns once the Host has the owner's answer.</summary>
    public async Task ToggleAsync(ToolchainRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.CanChange || !row.HasAction)
        {
            return;
        }

        bool kept = await SaveAsync(
            () => Calls.CallAsync<ToolchainPathBody, ToolchainListBody>(row.Granted ? UiMethods.ToolchainRevoke : UiMethods.ToolchainGrant, new ToolchainPathBody(row.Path), cancellationToken),
            row.Title + (row.Granted ? " was removed. Commands can no longer run it." : " was allowed. Commands in new sessions can run it.")).ConfigureAwait(false);
        if (kept)
        {
            await LoadAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public override void OnEvent(Envelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (State is SettingsPageState.Ready or SettingsPageState.Empty && HostReads.WorkspaceEvent(envelope))
        {
            _ = LoadAsync(CancellationToken.None);
        }
    }

    private void Show(IReadOnlyList<ToolchainRow> rows)
    {
        Rows.Clear();
        foreach (ToolchainRow row in rows)
        {
            Rows.Add(row);
        }
    }
}
