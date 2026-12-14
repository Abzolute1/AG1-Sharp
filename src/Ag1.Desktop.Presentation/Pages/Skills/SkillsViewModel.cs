using System.Collections.ObjectModel;
using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// Settings → Skills (skills of 2026-12-10): every skill the Host knows, as <c>skill.list</c> gives it, each with one switch. Turning
/// one on is <c>skill.enable</c> for exactly that skill, from exactly its source, and turning it off <c>skill.disable</c>; both save at once
/// and the list is read again, so the page always shows what the Host holds. A skill the Host will not serve says why in its own words.
/// Installing and removing stay with <c>ag1s skill</c>, which the page names.
/// </summary>
public sealed class SkillsViewModel : SettingsPageModel
{
    public SkillsViewModel(ISettingsCalls calls, IUiDispatcher ui)
        : base(calls, ui)
    {
    }

    /// <summary>The skills, in the Host's order: by name, then by source.</summary>
    public ObservableCollection<SkillRow> Skills { get; } = [];

    /// <summary>Where AG1 keeps the skills it installs, for the line that says how to add one.</summary>
    public string Store { get; private set; } = string.Empty;

    /// <summary>The line that says how to add a skill.</summary>
    public static string AddLine => "To add a skill, run  ag1s skill install <folder>  in a terminal. It arrives turned off, for you to read first.";

    /// <inheritdoc />
    protected override async Task<bool> ReadAsync(CancellationToken cancellationToken)
    {
        SkillListBody listed = await Calls.CallAsync<EmptyBody, SkillListBody>(SkillMethods.List, new EmptyBody(), cancellationToken).ConfigureAwait(false);
        Ui.Post(() =>
        {
            Store = listed.Store;
            Skills.Clear();
            foreach (SkillSummaryBody summary in listed.Skills)
            {
                Skills.Add(SkillRow.Of(summary));
            }
        });
        return listed.Skills.Count == 0;
    }

    /// <summary>Turns <paramref name="row"/> on or off, at once, and reads the list again.</summary>
    public Task<bool> SwitchAsync(SkillRow row, bool on, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        return !CanChange || !row.CanSwitch || on == row.IsOn
            ? Task.FromResult(on == row.IsOn)
            : SaveAsync(
                async () =>
                {
                    if (on)
                    {
                        _ = await Calls.CallAsync<SkillRefBody, SkillShowBody>(SkillMethods.Enable, new SkillRefBody(row.Name, row.Source), cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        _ = await Calls.CallAsync<SkillRefBody, SkillListBody>(SkillMethods.Disable, new SkillRefBody(row.Name, row.Source), cancellationToken).ConfigureAwait(false);
                    }

                    _ = await ReadAsync(cancellationToken).ConfigureAwait(false);
                },
                on ? "Turned on: a model is given it from the next message" : "Turned off");
    }
}
