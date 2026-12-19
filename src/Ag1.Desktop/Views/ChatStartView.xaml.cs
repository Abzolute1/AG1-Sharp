using System.ComponentModel;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Ag1.Desktop.Views;

/// <summary>
/// The start (<see cref="ChatStart"/>): its line, its box and the three points, shown as the start says; Enter sends, Shift+Enter starts
/// a new line. When it shows and what a send does are <see cref="ChatStartPresenter"/>'s and the start's.
/// </summary>
internal sealed partial class ChatStartView : UserControl
{
    private ChatStart? _start;
    private Action? _send;
    private Action? _chooseProject;
    private Action? _useThisComputer;

    public ChatStartView()
    {
        InitializeComponent();
        Images = new ImageComposer(Box, Toolbar, ImagePanel, ImageActions, Card);
        Visibility = Visibility.Collapsed;
        Upper.SizeChanged += (_, args) =>
        {
            // A scroll presenter can arrange narrow content at its desired size. Measure the heading
            // against the same available width as the composer, also after the sidebar toggles.
            Welcome.Width = Math.Max(0, args.NewSize.Width - 8);
            double space = args.NewSize.Height;
            Mark.Visibility = space >= 192 ? Visibility.Visible : Visibility.Collapsed;
            Welcome.Margin = new Thickness(0, Math.Clamp((space - 144) * 0.20, 4, 144), 0, 0);
        };
        Screen.SizeChanged += (_, args) =>
        {
            double width = args.NewSize.Width;
            Dock.Padding = width < 500 ? new Thickness(12, 0, 12, 8) : new Thickness(24, 0, 24, 12);
            ComputerLabel.Visibility = width < 400 ? Visibility.Collapsed : Visibility.Visible;
            Box.MaxHeight = Math.Clamp(args.NewSize.Height * 0.38, 60, 240);
        };
        Card.SizeChanged += (_, args) => AccessPicker.MaxWidth = Math.Clamp(args.NewSize.Width * 0.30, 56, 156);
        foreach (string point in ChatStart.Points)
        {
            PointList.Children.Add(new TextBlock { Text = point, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Style = (Style)Application.Current.Resources["Ag1TextCaption"] });
        }

        Box.TextChanged += (_, _) =>
        {
            if (_start is not null)
            {
                _start.Text = Box.Text;
            }

            Settle();
        };
        Box.PreviewKeyDown += (_, args) => OnKey(args);
        SendButton.Click += (_, _) => _send?.Invoke();
        ProjectPickerButton.Click += (_, _) => _chooseProject?.Invoke();
        ThisComputer.Click += (_, _) => _useThisComputer?.Invoke();
    }

    /// <summary>Shows <paramref name="start"/>; <paramref name="send"/> sends what its box holds.</summary>
    internal void Attach(ChatStart start, Action send, Action chooseProject, Action useThisComputer, Action openImages)
    {
        ArgumentNullException.ThrowIfNull(start);
        ImagesButton.Click += (_, _) => openImages();
        (_start, _send, _chooseProject, _useThisComputer) = (start, send, chooseProject, useThisComputer);
        start.PropertyChanged += OnChanged;
        Settle();
    }

    internal ImageComposer Images { get; }

    internal bool NeedsModel { get; private set; }

    internal void ShowSetup(bool needsModel)
    {
        NeedsModel = needsModel;
        string send = needsModel ? "Choose a model to send" : "Send the message";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(SendButton, send);
        ToolTipService.SetToolTip(SendButton, needsModel ? send : "Send (Enter)");
        Settle();
    }

    /// <summary>The same picker parts as the session composer, here for the chat that has not been made yet.</summary>
    internal ComposerParts PickerParts => new(AccessPicker, AccessLabel, ModelPicker, ModelLabel, ModelEffort, Card, Box);

    /// <summary>The project button is the folder chooser's anchor.</summary>
    internal FrameworkElement ProjectPickerAnchor => ProjectPickerButton;

    /// <summary>Puts the keyboard in the box.</summary>
    internal void FocusBox() => Box.Focus(FocusState.Programmatic);

    private void OnChanged(object? sender, PropertyChangedEventArgs args) => Settle();

    internal void Settle()
    {
        if (_start is not { } start)
        {
            return;
        }

        GreetingLine.Text = Images.Editor is null ? start.Line : "What should we create?";
        if (!string.Equals(Box.Text, start.Text, StringComparison.Ordinal))
        {
            Box.Text = start.Text;
        }

        // The picker replaces this fallback as soon as it has read the Host's richer model name.  Do not overwrite a choice made
        // from this screen when another property on the start changes.
        if (ModelLabel.Text.Length == 0)
        {
            ModelLabel.Text = start.Model;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ModelPicker, start.Model.Length == 0 ? "The default model" : "Model: " + start.Model);
        }
        string project = start.Place is { Length: > 3 } place && place.StartsWith("In ", StringComparison.Ordinal) ? place[3..] : "Choose project";
        ProjectLabel.Text = project;
        ToolTipService.SetToolTip(ProjectPickerButton, project);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ProjectPickerButton, start.WorkspaceId is null ? "Choose project" : "Project: " + project);
        Problem.Text = start.Notice ?? string.Empty;
        Problem.Visibility = start.Notice is null ? Visibility.Collapsed : Visibility.Visible;
        Setup.Visibility = NeedsModel && Images.Editor is null ? Visibility.Visible : Visibility.Collapsed;
        PointList.Visibility = !NeedsModel && start.ShowsPoints && Images.Editor is null ? Visibility.Visible : Visibility.Collapsed;
        if (Images.Editor is null)
        {
            Box.IsReadOnly = start.IsSending;
        }
        ProjectPickerButton.IsEnabled = !start.IsSending;
        SendButton.IsEnabled = !start.IsSending && start.Text.Trim().Length > 0;
    }

    private void OnKey(KeyRoutedEventArgs args)
    {
        bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (Images.Handle(args, shift) || args.Key != VirtualKey.Enter)
        {
            return;
        }

        if (!shift)
        {
            args.Handled = true;
            _send?.Invoke();
        }
    }
}
