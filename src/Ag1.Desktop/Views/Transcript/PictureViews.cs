using System.Globalization;
using System.Text;
using Ag1.Desktop.Presentation.Conversation;
using Ag1.Desktop.Presentation.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// A picture a model shows, where it shows it (images out of 2026-12-05, rows D-P8-110 to D-P8-112): an answer's Markdown image, a model's
/// own image, or an MCP result's. A kept picture is presented as the owner's own pasted images are, in the same frame, opening larger on
/// a click and copying or saving from its menu (<see cref="Pictures"/>), its size known before its pixels come, never wider than the
/// column; an SVG drawing is read as its text and drawn through the same safe cleaner as a drawing in a code block. While the answer
/// arrives the picture's name stands quietly in its place; a picture that is not shown is one quiet line that says why; a web picture is
/// its link and that line. Nothing here fetches anything.
/// </summary>
internal static class PictureViews
{
    /// <summary>The element of <paramref name="picture"/>, its parts' automation ids from <paramref name="id"/>, at most the given box.</summary>
    public static FrameworkElement Of(AnswerPicture picture, string id, double maxWidth = AnswerPicture.MaxWidth, double maxHeight = AnswerPicture.MaxHeight)
    {
        ArgumentNullException.ThrowIfNull(picture);
        FrameworkElement shown = picture switch
        {
            { Image: { } image, Drawing: true } => Drawing(picture, image, id),
            { Image: { } image } => Thumbnail(picture, image, id, maxWidth, maxHeight),
            { IsWeb: true } => Web(picture, id),
            { Problem: { } problem } => Line(picture.Name + " · " + problem, id + ".problem"),
            _ => Line(picture.Name, id + ".waiting"),
        };
        AutomationProperties.SetAutomationId(shown, AutomationProperties.GetAutomationId(shown) is { Length: > 0 } given ? given : id);
        return shown;
    }

    /// <summary>Use a previous result as the starting image without sending it anywhere.</summary>
    internal static FrameworkElement WithActions(AnswerPicture picture, string id)
    {
        FrameworkElement thumbnail = Of(picture, id);
        if (picture is not { Drawing: false, Image: { Reader: { } reader } image })
        {
            return thumbnail;
        }

        FitResult(thumbnail);
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(thumbnail);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var edit = new Button { Content = "Edit", Style = Ui.Style("Ag1CompactButton") };
        AutomationProperties.SetName(edit, "Edit this image in chat");
        AutomationProperties.SetAutomationId(edit, id + ".edit");
        edit.Click += (_, _) => reader.Edit?.Invoke(image);
        edit.Loaded += (_, _) => edit.IsEnabled = reader.Edit is not null;
        var save = new Button { Content = "Save as…", Style = Ui.Style("Ag1CompactButton") };
        AutomationProperties.SetName(save, "Save a copy of this image");
        AutomationProperties.SetAutomationId(save, id + ".save");
        save.Click += (_, _) => Faults.Run(() => Pictures.SaveAsync(Picture.Of(image), save.XamlRoot));
        actions.Children.Add(edit);
        actions.Children.Add(save);
        panel.Children.Add(actions);
        return panel;
    }

    // Keep a generated result, its actions and the end of the turn in view. The source
    // dimensions and the full-size reader are independent of the transcript preview.
    private static void FitResult(FrameworkElement picture)
    {
        ScrollViewer? viewport = null;
        picture.Loaded += (_, _) =>
        {
            for (DependencyObject? parent = picture; parent is not null; parent = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(parent))
            {
                if (parent is ScrollViewer scroll)
                {
                    Detach();
                    viewport = scroll;
                    viewport.SizeChanged += Resized;
                    Measure(scroll.ActualHeight);
                    break;
                }
            }
        };
        picture.Unloaded += (_, _) => Detach();

        void Resized(object _, SizeChangedEventArgs args) => Measure(args.NewSize.Height);

        void Measure(double height) => picture.MaxHeight = Math.Clamp(height - 176, 128, AnswerPicture.MaxHeight);

        void Detach()
        {
            if (viewport is not null)
            {
                viewport.SizeChanged -= Resized;
                viewport = null;
            }
        }
    }

    /// <summary>A kept PNG or JPEG: the pasted images' thumbnail, at its own size within the box, scaled down with the column.</summary>
    private static Viewbox Thumbnail(AnswerPicture picture, ShownImage image, string id, double maxWidth, double maxHeight)
    {
        (double width, double height) = ShownImage.Fit(image.Width, image.Height, maxWidth, maxHeight);
        Button thumbnail = Pictures.Thumbnail(Picture.Of(image), width, height, id + ".picture", Named(picture, image));
        return new Viewbox { Child = thumbnail, StretchDirection = StretchDirection.DownOnly, MaxWidth = width, HorizontalAlignment = HorizontalAlignment.Left };
    }

    /// <summary>A kept SVG drawing: its text read from the Host, then cleaned and drawn as a code block's drawing is.</summary>
    private static Grid Drawing(AnswerPicture picture, ShownImage image, string id)
    {
        var figure = new SvgFigure(bare: true);
        var holder = new Grid();
        TextBlock waiting = Line(picture.Name, id + ".waiting");
        holder.Children.Add(waiting);
        holder.Children.Add(figure.Element);
        Faults.Run(async () =>
        {
            string? svg = await image.ReadAsync(1, withFile: true, CancellationToken.None).ConfigureAwait(true) is { File: { } file }
                ? Encoding.UTF8.GetString(Convert.FromBase64String(file))
                : null;
            if (svg is null)
            {
                waiting.Text = picture.Name + " · " + Contracts.Model.AnswerPictureWords.Unreadable;
                return;
            }

            waiting.Visibility = Visibility.Collapsed;
            figure.Show(svg, id, whole: true);
        });
        return holder;
    }

    /// <summary>A web picture: its link, opened only when the reader asks, and the line that says web pictures are not loaded.</summary>
    private static StackPanel Web(AnswerPicture picture, string id)
    {
        var link = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = Ui.Style("Ag1TextBody") };
        string words = picture.Caption.Trim().Length > 0 ? picture.Caption.Trim() : picture.Target;
        foreach (Inline inline in InlineText.Of(new MarkdownRun(words, Target: picture.Target), link, id + ".link"))
        {
            link.Inlines.Add(inline);
        }

        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(link);
        panel.Children.Add(Line(Contracts.Model.AnswerPictureWords.Web, id + ".problem"));
        return panel;
    }

    /// <summary>One quiet line.</summary>
    private static TextBlock Line(string text, string id)
    {
        TextBlock line = Ui.Text("Ag1TextCaption", text, "Ag1MutedForegroundBrush");
        line.TextWrapping = TextWrapping.Wrap;
        line.IsTextSelectionEnabled = true;
        AutomationProperties.SetAutomationId(line, id);
        return line;
    }

    private static string Named(AnswerPicture picture, ShownImage image) => string.Create(
        CultureInfo.InvariantCulture, $"Picture {picture.Name}, {image.Width} by {image.Height} pixels");
}
