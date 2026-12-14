using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Models → Working memory: how much of the conversation each model keeps in view, one row per model in one thin frame
/// (<see cref="MemoryRowView"/>), saved at once and applied from the next message, said quietly under the lead. Then the project's
/// instructions (2026-12-10): one switch for every session, in the same kind of frame.
/// </summary>
internal sealed class MemoryView : HostTopicView<MemoryViewModel>
{
    private bool _showing;

    public MemoryView()
        : base("How much of the conversation each model keeps in view. Nothing is lost either way: what is not in view stays stored, and the model reads it back when it needs it.", "memory")
    {
        Root.Children.Insert(1, new TextBlock { Text = "A change applies from the next message.", Style = SettingsParts.Style("Ag1SettingsLead"), TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap });
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading the working memory of your models…";

    /// <inheritdoc />
    protected override MemoryViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override void Watch(MemoryViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Models.CollectionChanged += (_, _) => Later();
        model.PropertyChanged += (_, changed) =>
        {
            if (changed.PropertyName is nameof(MemoryViewModel.Instructions) or nameof(MemoryViewModel.HasInstructions))
            {
                Later();
            }
        };
    }

    /// <inheritdoc />
    protected override void Fill(MemoryViewModel model)
    {
        Body.Children.Add(SettingsParts.Heading("Your models", first: true));
        if (model.IsEmpty || model.Models.Count == 0)
        {
            Body.Children.Add(SettingsStates.Empty(
                "No model to set up yet",
                "Add a provider's key in Providers, or a model file in Local models. Each model's working memory is set here.",
                "memory.empty",
                SettingsSection.Of("models.memory")!.Icon,
                "Open Providers",
                () => Context?.Nav.Show("models")));
            AddInstructions(model);
            return;
        }

        Border frame = SettingsParts.Frame(model.Models.Select(row => (Microsoft.UI.Xaml.UIElement)new MemoryRowView(row, model)));
        AutomationProperties.SetAutomationId(frame, "memory.models");
        AutomationProperties.SetName(frame, "Working memory of your models");
        Body.Children.Add(frame);
        Body.Children.Add(BehaviourParts.Help("Auto is the usual choice: it is measured for each model and keeps adjusting during a session. A session given its own working memory keeps it."));
        AddInstructions(model);
    }

    /// <summary>The project's instructions: one switch, saved at once, applied from each session's next message; nothing for an older Host.</summary>
    private void AddInstructions(MemoryViewModel model)
    {
        if (!model.HasInstructions)
        {
            return;
        }

        var toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = model.Instructions, IsEnabled = model.CanChange };
        AutomationProperties.SetAutomationId(toggle, "memory.instructions");
        AutomationProperties.SetName(toggle, "Give the model the project's instructions");
        toggle.Toggled += (_, _) =>
        {
            if (!_showing)
            {
                Faults.Run(async () =>
                {
                    _ = await model.SetInstructionsAsync(toggle.IsOn, CancellationToken.None).ConfigureAwait(true);
                    _showing = true;
                    toggle.IsOn = model.Instructions;
                    _showing = false;
                });
            }
        };
        Body.Children.Add(SettingsParts.Heading("Project instructions"));
        Body.Children.Add(SettingsParts.Frame([BehaviourParts.FormRow("Give the model the project's instructions", new TextBlock { Text = MemoryViewModel.InstructionsLine }, toggle)]));
    }
}
