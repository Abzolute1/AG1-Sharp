using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → Memories (owner memory of 2026-12-12): the switch "Memories about you", on by default; one plain line that says what is
/// given to the model, true in both states of the switch, and how many of 40 are in use; an add box; one thin frame of the entries about
/// the owner, each its words over a quiet line of when it changed and by whom, with Turn off, Edit and Delete at the right, or Turn on for
/// one that is off. With the switch off the entries are listed dimmed and can still be added, edited and deleted. Edit turns the row into
/// its own box in place; Delete asks once more in the row itself, saying what deleting means. Under them, the switch "Notes about folders"
/// and each granted folder's entries, with Delete only. Every control is a switch, a button or a box in the tab order, and Enter saves a
/// box, Escape leaves it.
/// </summary>
internal sealed class MemoriesView : HostTopicView<MemoriesViewModel>
{
    /// <summary>The data of the page's icon: a bookmark.</summary>
    public const string Icon = "M4,2.5 H12 V13.5 L8,10.5 L4,13.5 Z";

    public MemoriesView()
        : base("What the model knows about you and how you like to work. Add your own here, or ask a model to remember something: it asks you first.", "memories")
    {
    }

    /// <inheritdoc />
    protected override string LoadingWords => "Reading your memories…";

    /// <inheritdoc />
    protected override MemoriesViewModel Make(ISettingsCalls calls, IUiDispatcher ui) => new(calls, ui);

    /// <inheritdoc />
    protected override void Watch(MemoriesViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.Entries.CollectionChanged += (_, _) => Later();
        model.Folders.CollectionChanged += (_, _) => Later();
    }

    /// <inheritdoc />
    protected override void OnChanged(MemoriesViewModel model, string? property) => Later();

    /// <inheritdoc />
    protected override void Fill(MemoriesViewModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Body.Children.Add(SettingsParts.Heading("About you", first: true));
        Body.Children.Add(Switch(model, folders: false));
        var given = new TextBlock { Text = (model.OwnerOn ? MemoriesViewModel.GivenLine : MemoriesViewModel.OffLine) + "  " + model.Count + " in use.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 8) };
        AutomationProperties.SetAutomationId(given, "memories.given");
        Body.Children.Add(given);
        Body.Children.Add(AddBox(model));
        if (model.Entries.Count == 0)
        {
            Body.Children.Add(SettingsStates.Empty("Nothing kept about you yet", "Add how you like to work above, or tell a model \"remember that I prefer…\" in a chat.", "memories.empty", Icon));
        }
        else
        {
            Border frame = SettingsParts.Frame(model.Entries.Select(row => (UIElement)Row(model, row, folder: false, dim: !model.OwnerOn)));
            AutomationProperties.SetAutomationId(frame, "memories.list");
            AutomationProperties.SetName(frame, "What the model is told about you");
            Body.Children.Add(frame);
        }

        Body.Children.Add(SettingsParts.Heading("About folders"));
        Body.Children.Add(Switch(model, folders: true));
        foreach (FolderMemories folder in model.Folders)
        {
            var path = new TextBlock { Text = folder.RootPath, Style = SettingsParts.Style("Ag1SettingsHelp"), Margin = new Thickness(0, 16, 0, 8) };
            Body.Children.Add(path);
            Border frame = SettingsParts.Frame(folder.Entries.Select(row => (UIElement)Row(model, row, folder: true, dim: !model.FoldersOn)));
            AutomationProperties.SetAutomationId(frame, "memories.folder." + folder.WorkspaceId);
            AutomationProperties.SetName(frame, "What models keep about " + folder.RootPath);
            Body.Children.Add(frame);
        }

        TextBlock foot = SettingsParts.Foot((model.FoldersOn ? MemoriesViewModel.FolderLine : MemoriesViewModel.FoldersOffLine) + (model.Folders.Count == 0 ? " Nothing is kept about a folder yet." : string.Empty));
        AutomationProperties.SetAutomationId(foot, "memories.folders.given");
        Body.Children.Add(foot);
    }

    /// <summary>The switch of memories about the owner, or of notes about folders: saved at once, for every session from its next message.</summary>
    private static Border Switch(MemoriesViewModel model, bool folders)
    {
        bool on = folders ? model.FoldersOn : model.OwnerOn;
        var toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = on, IsEnabled = model.CanChange };
        string name = folders ? "Notes about folders" : "Memories about you";
        AutomationProperties.SetAutomationId(toggle, folders ? "memories.folders.switch" : "memories.switch");
        AutomationProperties.SetName(toggle, name);
        toggle.Toggled += (_, _) => Faults.Run(async () => await model.SwitchAsync(folders, toggle.IsOn, CancellationToken.None).ConfigureAwait(true));
        return SettingsParts.Frame([SettingsParts.Setting(name, folders ? "Give models what they kept about the folder they work in." : "Give the model these entries with each message, in every session.", toggle)]);
    }

    private static Grid AddBox(MemoriesViewModel model)
    {
        var box = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), PlaceholderText = "Reply briefly in British English", VerticalAlignment = VerticalAlignment.Center, MaxLength = MemoryMethods.MostText, MinWidth = 0, IsEnabled = model.CanChange };
        AutomationProperties.SetAutomationId(box, "memories.add.text");
        AutomationProperties.SetName(box, "Something the model should always know about you");
        var add = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Add", IsEnabled = model.CanChange, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(add, "memories.add");
        AutomationProperties.SetName(add, "Add it to what the model is told about you");
        add.Click += (_, _) => Faults.Run(() => model.AddAsync(box.Text, CancellationToken.None));
        Enter(box, () => model.AddAsync(box.Text, CancellationToken.None), null);
        Grid line = Line(box, add);
        line.MinHeight = 0;
        line.Padding = new Thickness(0, 0, 0, 12);
        return line;
    }

    private static Grid Row(MemoriesViewModel model, MemoryEntryRow row, bool folder, bool dim)
    {
        if (string.Equals(model.Editing, row.Id, StringComparison.Ordinal) && !folder)
        {
            var box = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), Text = row.Text, VerticalAlignment = VerticalAlignment.Center, MaxLength = MemoryMethods.MostText, MinWidth = 0, AcceptsReturn = false };
            AutomationProperties.SetAutomationId(box, row.AutomationId + ".text");
            AutomationProperties.SetName(box, "The entry's new words");
            box.Loaded += (_, _) => box.Focus(FocusState.Programmatic);
            Enter(box, () => model.EditAsync(row, box.Text, CancellationToken.None), () => model.Edit(null));
            return Line(box, Buttons(
                Button("Save", row.AutomationId + ".save", "Save the new words", "Ag1SettingsButton", () => model.EditAsync(row, box.Text, CancellationToken.None)),
                Button("Cancel", row.AutomationId + ".cancel", "Keep the words as they were", "Ag1SettingsQuiet", () => Done(() => model.Edit(null)))));
        }

        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = row.Text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Foreground = SettingsParts.Brush(row.IsActive && !dim ? "Ag1ForegroundBrush" : "Ag1SubtleForegroundBrush") });
        bool confirming = string.Equals(model.Confirming, row.Id, StringComparison.Ordinal);
        words.Children.Add(new TextBlock { Text = confirming ? "Delete for good? " + MemoryMethods.DeleteNote : row.Line, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        StackPanel end = confirming
            ? Buttons(
                Button("Delete", row.AutomationId + ".confirm", "Delete this entry for good", "Ag1SettingsButton", () => model.DeleteAsync(row, CancellationToken.None)),
                Button("Keep", row.AutomationId + ".keep", "Keep this entry", "Ag1SettingsQuiet", () => Done(model.Keep)))
            : Buttons([.. Actions(model, row, folder)]);
        Grid line = Line(words, end);
        AutomationProperties.SetAutomationId(line, row.AutomationId);
        AutomationProperties.SetName(line, row.Text + ". " + row.Line);
        return line;
    }

    private static IEnumerable<Button> Actions(MemoriesViewModel model, MemoryEntryRow row, bool folder)
    {
        if (!row.IsActive)
        {
            yield return Button("Turn on", row.AutomationId + ".on", "Give this entry to the model again", "Ag1SettingsButton", () => model.TurnOnAsync(row, CancellationToken.None), model.CanChange);
        }
        else if (!folder)
        {
            yield return Button("Turn off", row.AutomationId + ".off", "Stop giving this entry to the model, and keep it", "Ag1SettingsQuiet", () => model.TurnOffAsync(row, CancellationToken.None), model.CanChange);
            yield return Button("Edit", row.AutomationId + ".edit", "Edit this entry", "Ag1SettingsQuiet", () => Done(() => model.Edit(row)), model.CanChange);
        }

        yield return Button("Delete…", row.AutomationId + ".delete", "Delete this entry", "Ag1SettingsButton", () => model.DeleteAsync(row, CancellationToken.None), model.CanChange);
    }

    private static Button Button(string words, string automationId, string name, string style, Func<Task> click, bool enabled = true)
    {
        var button = new Button { Style = SettingsParts.Style(style), Content = words, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => Faults.Run(click);
        return button;
    }

    private static StackPanel Buttons(params Button[] buttons)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        foreach (Button button in buttons)
        {
            panel.Children.Add(button);
        }

        return panel;
    }

    private static Grid Line(FrameworkElement start, FrameworkElement end)
    {
        var line = new Grid { MinHeight = 56, Padding = new Thickness(16, 8, 16, 8), ColumnSpacing = 12 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(start);
        Grid.SetColumn(end, 1);
        line.Children.Add(end);
        return line;
    }

    /// <summary>Enter in <paramref name="box"/> runs <paramref name="save"/>; Escape runs <paramref name="leave"/> when there is one.</summary>
    private static void Enter(TextBox box, Func<Task> save, Action? leave) => box.KeyDown += (_, args) =>
    {
        if (args.Key == Windows.System.VirtualKey.Enter)
        {
            args.Handled = true;
            Faults.Run(save);
        }
        else if (args.Key == Windows.System.VirtualKey.Escape && leave is not null)
        {
            args.Handled = true;
            leave();
        }
    };

    private static Task Done(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}
