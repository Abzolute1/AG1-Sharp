using System.Globalization;
using Ag1.Desktop.Presentation.Design;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace Ag1.Desktop.Views.Settings;

/// <summary>Configure image providers once, away from the message the owner is writing.</summary>
internal sealed class ImageSettings(bool cloud) : ISettingsTopicView
{
    private readonly StackPanel _page = new();

    public FrameworkElement View => _page;

    public UIElement? TitleActions => null;

    public bool NeedsHost => false;

    public void Attach(ShellContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _page.Children.Add(cloud ? OpenAi(context.Preferences) : Local(context.Preferences));
    }

    public Task ShowAsync(string page) => Task.CompletedTask;

    public void Left()
    {
    }

    private static StackPanel Local(DisplayPreferences preferences)
    {
        const string Details = "Use the API port of a trusted WebUI or sd-server running on this PC.";
        var description = new TextBlock { Text = Details };
        var port = new TextBox
        {
            Style = SettingsParts.Style("Ag1SettingsTextBox"),
            Text = preferences.ImagePort.ToString(CultureInfo.InvariantCulture),
            Width = 112,
            MaxLength = 5,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
        };
        AutomationProperties.SetName(port, "Local image server port");
        AutomationProperties.SetAutomationId(port, "settings.images.port");
        AutomationProperties.SetLiveSetting(description, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);

        void Commit()
        {
            if (ImagePreferences.TryPort(port.Text, out int number))
            {
                preferences.ImagePort = number;
                description.Text = Details;
            }
            else
            {
                description.Text = "Use a port from 1024 to 65535. Your previous port is still in use.";
            }

            port.Text = preferences.ImagePort.ToString(CultureInfo.InvariantCulture);
        }

        port.LostFocus += (_, _) => Commit();
        port.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter)
            {
                args.Handled = true;
                Commit();
            }
        };

        const string Name = "Let chat models make images";
        ToggleSwitch toggle = Switch(Name, "settings.images.local", preferences.Images.LocalChat,
            on => preferences.Images = preferences.Images with { LocalChat = on });
        var size = SettingsControls.Dropdown(
            ["Square · 512 × 512", "Landscape · 768 × 512", "Portrait · 512 × 768", "Square · 1024 × 1024"],
            preferences.Images.LocalSize, index => preferences.Images = preferences.Images with { LocalSize = index },
            208, "settings.images.local.size", "Local image size");

        var rows = new List<UIElement>();
        if (preferences.ImageEngine is { } engine)
        {
            rows.Add(QwenImageSection.Row(engine, port, description, Details));
        }

        rows.Add(SettingsParts.Setting(Name, "Use this PC to create and edit pictures. A hosted chat model can still receive your photos. For a fully local edit, choose Local image in the model menu.", toggle));
        rows.Add(SettingsParts.Setting("Server port", description, port));
        rows.Add(SettingsParts.Setting("Local image size", "Choose the starting size for a new picture.", size));
        return SettingsParts.Group("Local images", [.. rows]);
    }

    private static StackPanel OpenAi(DisplayPreferences preferences)
    {
        const string Name = "Use OpenAI Images";
        ToggleSwitch toggle = Switch(Name, "settings.images.openai", preferences.Images.Cloud,
            on => preferences.Images = preferences.Images with { Cloud = on });
        var model = SettingsControls.Dropdown(
            ["Sunburst", "Flare", "GPT Image 2"], preferences.Images.CloudModel,
            index => preferences.Images = preferences.Images with { CloudModel = index },
            176, "settings.images.openai.model", "OpenAI image model");
        var size = SettingsControls.Dropdown(
            ["Square · 1024 × 1024", "Landscape · 1536 × 1024", "Portrait · 1024 × 1536"],
            preferences.Images.CloudSize, index => preferences.Images = preferences.Images with { CloudSize = index },
            216, "settings.images.openai.size", "OpenAI image size");

        return SettingsParts.Group("OpenAI Images",
            SettingsParts.Setting(Name, "Allow supported OpenAI chats to generate pictures and show OpenAI Image in the model menu. Requests use your API key and can cost money. Edits send the working image and selection to OpenAI.", toggle),
            SettingsParts.Setting("OpenAI image model", "Sunburst prioritizes detail. Flare prioritizes speed.", model),
            SettingsParts.Setting("OpenAI image size", "Used when you select OpenAI Image directly. Chat models choose a size automatically.", size),
            SettingsParts.Setting("Image charges", "API charges are separate from a ChatGPT subscription. AG1 blocks paid image requests while spend limits are set.", null));
    }

    private static ToggleSwitch Switch(string name, string id, bool on, Action<bool> set)
    {
        var toggle = new ToggleSwitch { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty, IsOn = on };
        AutomationProperties.SetName(toggle, name);
        AutomationProperties.SetAutomationId(toggle, id);
        toggle.Toggled += (_, _) => set(toggle.IsOn);
        return toggle;
    }
}
