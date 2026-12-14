using Ag1.Desktop.Presentation.Conversation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Transcript;

/// <summary>
/// The decision card (the owner, 2026-12-10), at the width of the text column: the explanation in v11's quiet hairline box, the question
/// under it in the body's weight (each left out when the answer just above says it already, <see cref="OfferBlock.ShowsQuestion"/>), and while the card is live a row of buttons, the recommended reply as the primary button and the others
/// as secondary ones. Each button shows its whole words, wrapped when long, and is reached by Tab and pressed by Enter or Space as any
/// button; nothing here takes the keyboard's focus. Once answered, the buttons go and a quiet line says what became of the offer. A card AG1
/// made by its own rule carries a quiet caption over it saying so (2026-12-11).
/// </summary>
internal sealed class OfferView : BlockView
{
    private readonly TextBlock _explanation = Ui.Text("Ag1TextUi", string.Empty, "Ag1MutedForegroundBrush");
    private readonly TextBlock _question = Ui.Text("Ag1TextBody", string.Empty, "Ag1ForegroundBrush");
    private readonly TextBlock _line = Ui.Text("Ag1TextCaption", string.Empty, "Ag1SubtleForegroundBrush");
    private readonly TextBlock _mark = Ui.Text("Ag1TextCaption", string.Empty, "Ag1SubtleForegroundBrush");
    private readonly ChoiceRow _choices = new();
    private readonly Border _box;
    private IReadOnlyList<OfferChoice> _shown = [];

    public OfferView()
    {
        _explanation.TextWrapping = TextWrapping.Wrap;
        _question.TextWrapping = TextWrapping.Wrap;
        _line.TextWrapping = TextWrapping.Wrap;
        _box = Ui.Block(_explanation);
        _box.Padding = new Thickness(12, 8, 12, 8);

        var card = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 4) };
        card.Children.Add(_mark);
        card.Children.Add(_box);
        card.Children.Add(_question);
        card.Children.Add(_choices);
        card.Children.Add(_line);
        Children.Add(card);
    }

    protected override void Show(TranscriptBlock block)
    {
        var offer = (OfferBlock)block;
        _explanation.Text = offer.Explanation;
        _question.Text = offer.Question;
        _box.Visibility = offer.ShowsExplanation ? Visibility.Visible : Visibility.Collapsed;
        _question.Visibility = offer.ShowsQuestion ? Visibility.Visible : Visibility.Collapsed;
        _mark.Text = offer.Mark;
        _mark.Visibility = offer.HasMark ? Visibility.Visible : Visibility.Collapsed;
        _line.Text = offer.Line;
        _line.Visibility = offer.HasLine ? Visibility.Visible : Visibility.Collapsed;
        if (!ReferenceEquals(_shown, offer.Choices))
        {
            _shown = offer.Choices;
            _choices.Children.Clear();
            foreach (OfferChoice choice in offer.Choices)
            {
                _choices.Children.Add(Button(choice));
            }
        }

        _choices.Visibility = offer.IsLive ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetAutomationId(this, offer.AutomationId);
        AutomationProperties.SetName(this, offer.AutomationName);
    }

    protected override void Release(TranscriptBlock block)
    {
        _shown = [];
        _choices.Children.Clear();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    private static Button Button(OfferChoice choice)
    {
        // The words exactly as sent, whole: wrapped inside the button when they are longer than the column, never cut.
        var words = new TextBlock { Text = choice.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
        var button = new Button
        {
            Style = Ui.Style(choice.IsRecommended ? "Ag1PrimaryButton" : "Ag1SecondaryButton"),
            Content = words,
        };
        AutomationProperties.SetAutomationId(button, choice.AutomationId);
        AutomationProperties.SetName(button, choice.AutomationName);
        button.Click += (_, _) => choice.Choose();
        return button;
    }
}
