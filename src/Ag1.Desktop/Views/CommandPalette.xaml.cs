using System.ComponentModel;
using Ag1.Desktop.Presentation.Shell;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Ag1.Desktop.Views;

/// <summary>
/// The command palette's sheet (v11, stage C). The keyboard stays in its field: typing filters, Up and Down (and Ctrl+P and Ctrl+N
/// as elsewhere) move the selection, Page Up and Page Down jump, Enter runs the selected result, Esc or Ctrl+K closes. A click on a
/// result runs it. The results change only with the query, so nothing moves under the pointer.
/// </summary>
internal sealed partial class CommandPalette : UserControl
{
    public CommandPalette()
    {
        InitializeComponent();
        Results.ItemsSource = ViewModel.Results;
        Search.TextChanged += (_, _) => ViewModel.Query = Search.Text;
        Search.PreviewKeyDown += OnKey;
        Results.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is PaletteEntry entry)
            {
                Chosen?.Invoke(entry);
            }
        };
        Results.ContainerContentChanging += (_, args) =>
        {
            // A container let go keeps no stale words: a screen reader never hears a result that is gone.
            PaletteEntry? entry = !args.InRecycleQueue && args.Item is PaletteEntry shown ? shown : null;
            AutomationProperties.SetAutomationId(args.ItemContainer, entry?.AutomationId ?? string.Empty);
            AutomationProperties.SetName(args.ItemContainer, entry?.AccessibleName ?? string.Empty);
        };
        ViewModel.PropertyChanged += OnChanged;
    }

    /// <summary>The palette's state.</summary>
    internal PaletteViewModel ViewModel { get; } = new();

    /// <summary>A result was chosen, by Enter or a click.</summary>
    internal Action<PaletteEntry>? Chosen { get; set; }

    /// <summary>The palette is to close without running anything.</summary>
    internal Action? Dismissed { get; set; }

    /// <summary>Opens on <paramref name="sessions"/> and <paramref name="commands"/>, with an empty field that has the keyboard.</summary>
    internal void Open(IReadOnlyList<SessionItem> sessions, IReadOnlyList<PaletteEntry> commands)
    {
        Search.Text = string.Empty;
        ViewModel.Open(sessions, commands);
        Follow();
    }

    /// <summary>Puts the keyboard in the field.</summary>
    internal void FocusSearch() => Search.Focus(FocusState.Keyboard);

    private void OnChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(PaletteViewModel.SelectedIndex) or nameof(PaletteViewModel.IsEmpty))
        {
            Follow();
        }
    }

    /// <summary>The list shows the selection the field's keys moved, in view; the empty state says why nothing is listed.</summary>
    private void Follow()
    {
        Results.SelectedIndex = ViewModel.SelectedIndex;
        if (ViewModel.Selected is { } selected)
        {
            Results.ScrollIntoView(selected);
        }

        Empty.Text = ViewModel.EmptyText;
        Empty.Visibility = ViewModel.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        Results.Visibility = ViewModel.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnKey(object _, KeyRoutedEventArgs args)
    {
        bool control = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        switch (args.Key)
        {
            case VirtualKey.Down:
            case VirtualKey.N when control:
                ViewModel.Move(1);
                break;
            case VirtualKey.Up:
            case VirtualKey.P when control:
                ViewModel.Move(-1);
                break;
            case VirtualKey.PageDown:
                ViewModel.Move(8);
                break;
            case VirtualKey.PageUp:
                ViewModel.Move(-8);
                break;
            case VirtualKey.Enter:
                if (ViewModel.Selected is { } entry)
                {
                    Chosen?.Invoke(entry);
                }

                break;
            case VirtualKey.Escape:
            case VirtualKey.K when control:
                Dismissed?.Invoke();
                break;
            default:
                return;
        }

        args.Handled = true;
    }
}
