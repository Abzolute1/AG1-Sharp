using Ag1.Desktop.Presentation.Approvals;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Ag1.Desktop.Approvals;

/// <summary>
/// The approval card's words as the sheet draws them (the owner's card of 2026-12-13, <see cref="ApprovalCard"/>): the thing asked about
/// whole in its quiet block, the line of why, the outside-rights line, the outside-content warning and the facts to read, and Details'
/// label and value lines. Each field to read is entered in the sheet's blocks, so the read gate of rule 1 sees it where it is drawn.
/// </summary>
internal static class ApprovalCardWords
{
    /// <summary>The closed card's words, added to <paramref name="body"/>; each field to read is entered in <paramref name="blocks"/>.</summary>
    public static void Closed(StackPanel body, ApprovalCard card, Dictionary<int, FrameworkElement> blocks)
    {
        ApprovalViewModel request = card.View;
        if (card.PathIndex >= 0)
        {
            Add(body, blocks, card.PathIndex, ApprovalFields.DiffHeading(request.Fields[card.PathIndex], request.Fields[card.Hero]));
        }

        if (card.Hero >= 0)
        {
            ApprovalFieldItem field = request.Fields[card.Hero];
            var hero = new StackPanel { Spacing = 4 };
            if (card.ShowsHeroLabel && !request.HeroIsDiff)
            {
                TextBlock label = Caption(field.Label, "approval.hero-label", "Ag1SubtleForegroundBrush");
                AutomationProperties.SetAccessibilityView(label, AccessibilityView.Raw);
                hero.Children.Add(label);
            }

            hero.Children.Add(request.HeroIsDiff
                ? ApprovalFields.Surface(ApprovalFields.Diff(field), new Thickness(0, 6, 0, 6))
                : ApprovalFields.Hero(field, request.Request.Fields[field.Index].Value, request.IsPlan));
            Add(body, blocks, card.Hero, hero);
        }

        TextBlock reason = Line(card.Reason, "approval.sentence", "Ag1SoftForegroundBrush");
        body.Children.Add(reason);
        if (card.ReasonIndex >= 0)
        {
            blocks[card.ReasonIndex] = reason;
        }

        if (card.Rights.Length > 0)
        {
            TextBlock rights = Line(string.Empty, "approval.outside-containment", "Ag1ForegroundBrush");
            if (card.RightsLabel.Length > 0)
            {
                rights.Inlines.Add(new Run { Text = card.RightsLabel + "  ", Foreground = Brush("Ag1SubtleForegroundBrush") });
            }

            rights.Inlines.Add(new Run { Text = card.Rights });
            AutomationProperties.SetName(rights, (card.RightsLabel.Length > 0 ? card.RightsLabel + ": " : string.Empty) + card.Rights);
            body.Children.Add(rights);
            if (card.RightsIndex >= 0)
            {
                blocks[card.RightsIndex] = rights;
            }
        }

        if (card.Warning.Length > 0)
        {
            body.Children.Add(Warning(card.Warning));
        }

        if (card.Facts.Count > 0)
        {
            Facts(body, card, blocks);
        }
    }

    /// <summary>Details' lines: label and value for everything the closed card does not say, the digest last with <paramref name="copy"/>.</summary>
    public static void Details(StackPanel details, ApprovalCard card, Button copy)
    {
        foreach (ApprovalCardLine line in card.DetailLines)
        {
            bool words = line.Id is "approval.sentence-full" or "approval.covers" or "approval.sources";
            Grid row = ApprovalFields.Row(line, prose: words);
            if (string.Equals(line.Id, "approval.digest", StringComparison.Ordinal))
            {
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                TextBlock value = row.Children.OfType<TextBlock>().Last();
                AutomationProperties.SetName(value, "Digest " + card.View.DigestPrefix);
                value.VerticalAlignment = VerticalAlignment.Center;
                copy.Margin = new Thickness(0, -4, 5, -4);
                Grid.SetColumn(copy, 2);
                row.Children.Add(copy);
            }

            details.Children.Add(row);
        }
    }

    /// <summary>A line of the card's own words, in the interface's type, wrapped, never cut.</summary>
    public static TextBlock Line(string text, string id, string brush)
    {
        TextBlock line = ApprovalFields.Text(text, "Ag1TextUi", brush);
        line.TextWrapping = TextWrapping.Wrap;
        line.LineHeight = 20;
        AutomationProperties.SetAutomationId(line, id);
        AutomationProperties.SetName(line, text);
        return line;
    }

    /// <summary>The request's other fields to read: on one quiet line when each is short, else a quiet row each.</summary>
    private static void Facts(StackPanel body, ApprovalCard card, Dictionary<int, FrameworkElement> blocks)
    {
        if (card.FactsInline)
        {
            // A sentence part, quieter than the two sentences above it: the labels in the meta colour, the values in the secondary one,
            // in the interface's type. The values as received stay in the automation name and the tooltip.
            TextBlock line = Caption(string.Empty, "approval.facts", "Ag1MutedForegroundBrush");
            for (int at = 0; at < card.Facts.Count; at++)
            {
                ApprovalFieldItem fact = card.Facts[at];
                line.Inlines.Add(new Run { Text = (at > 0 ? "  ·  " : string.Empty) + fact.Label + " ", Foreground = Brush("Ag1SubtleForegroundBrush") });
                line.Inlines.Add(new Run { Text = ApprovalCard.FactValue(fact.Label, fact.Text) });
            }

            string exact = string.Join("; ", card.Facts.Select(static fact => fact.AccessibleName));
            AutomationProperties.SetName(line, exact);
            ToolTipService.SetToolTip(line, exact);
            body.Children.Add(line);
            foreach (ApprovalFieldItem fact in card.Facts)
            {
                blocks[Position(card.View, fact)] = line;
            }

            return;
        }

        var rows = new StackPanel { Spacing = 4 };
        foreach (ApprovalFieldItem fact in card.Facts)
        {
            Grid row = ApprovalFields.Row(fact, card.View.IsPlan);
            blocks[Position(card.View, fact)] = row;
            rows.Children.Add(row);
        }

        body.Children.Add(rows);
    }

    /// <summary>The outside-content warning: a small sign and one line, in the theme's warning amber, never the destructive red.</summary>
    private static Grid Warning(string text)
    {
        var line = new Grid { ColumnSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var sign = new FontIcon { Glyph = ((char)0xE7BA).ToString(), FontSize = 12, Foreground = Brush("Ag1WarningBrush"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) };
        AutomationProperties.SetAccessibilityView(sign, AccessibilityView.Raw);
        line.Children.Add(sign);
        TextBlock words = Line(text, "approval.taint", "Ag1WarningBrush");
        Grid.SetColumn(words, 1);
        line.Children.Add(words);
        return line;
    }

    private static int Position(ApprovalViewModel request, ApprovalFieldItem field)
    {
        for (int at = 0; at < request.Fields.Count; at++)
        {
            if (ReferenceEquals(request.Fields[at], field))
            {
                return at;
            }
        }

        throw new InvalidOperationException("A fact is not one of the request's fields.");
    }

    private static void Add(StackPanel body, Dictionary<int, FrameworkElement> blocks, int index, FrameworkElement block)
    {
        blocks[index] = block;
        body.Children.Add(block);
    }

    private static TextBlock Caption(string text, string id, string brush)
    {
        TextBlock caption = ApprovalFields.Text(text, "Ag1TextCaption", brush);
        caption.TextWrapping = TextWrapping.Wrap;
        AutomationProperties.SetAutomationId(caption, id);
        AutomationProperties.SetName(caption, text);
        return caption;
    }

    private static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
