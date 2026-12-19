using Ag1.Setup;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Ag1.Installer;

/// <summary>Preserve the display's chosen type size and keep the actions within reach on small screens.</summary>
internal sealed partial class SetupWindow
{
    private SetupPage? _lastPage;

    private void Fit(Size available)
    {
        bool shortWindow = available.Height < WindowHeight - 1;
        bool narrow = available.Width < 580;
        bool compact = shortWindow || narrow;
        double inset = compact ? 20 : 48;

        // Give up decoration before wrapping the instructions into a narrow column.
        double art = available.Width >= 820 ? Math.Min(300, available.Width - 620) : 0;
        ArtColumn.Width = new GridLength(art);
        ArtPanel.Visibility = Shown(art > 0);
        Brand.Margin = new Thickness(inset, 0, 0, 0);
        PageContent.Padding = new Thickness(inset, compact ? 8 : 24, inset, compact ? 8 : 12);
        WelcomePanel.Margin = new Thickness(0, compact ? 12 : 24, 0, 0);
        WelcomePanel.Spacing = compact ? 8 : 12;
        StepsPanel.Margin = new Thickness(0, compact ? 8 : 28, 0, 0);
        EndPanel.Margin = new Thickness(0, compact ? 12 : 24, 0, 0);
        ReasonScroll.MaxHeight = shortWindow ? 88 : 120;
        foreach (var entry in _rows)
        {
            entry.Line.Height = compact ? 28 : 32;
        }

        Footer.Padding = new Thickness(inset, compact ? 8 : 16, inset, compact ? 12 : 32);
        Footer.ColumnSpacing = compact ? 12 : 24;
        // At the smallest widths the Done page has three buttons. Give its note a full line.
        Grid.SetRow(Actions, narrow ? 1 : 0);
        Grid.SetColumnSpan(NoteText, narrow ? 2 : 1);
        NoteText.Margin = new Thickness(0, 0, 0, narrow ? 4 : 0);
    }

    private void StartPage(SetupPage page)
    {
        if (page != _lastPage)
        {
            _lastPage = page;
            // A scroll position from a previous page must never hide the next heading.
            _ = Body.ChangeView(null, 0, null, disableAnimation: true);
            _ = ReasonScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
    }
}
