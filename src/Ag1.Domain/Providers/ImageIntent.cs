using System.Text.RegularExpressions;

namespace Ag1.Domain.Providers;

/// <summary>
/// Only the owner's current words can require a picture. Uncertain requests are left to
/// the model. Quoted examples, commands, questions about images and text deliverables
/// must never force an image call. This decision is independent of provider permission.
/// </summary>
public static partial class ImageIntent
{
    private const string Artwork = @"(?:images?|pictures?|photos?|photographs?|illustrations?|paintings?|drawings?|portraits?|wallpapers?|renders?|artwork|posters?|logos?|icons?|sketch(?:es)?|concept art|cover art|art prints?|banners?|avatars?|thumbnails?|stickers?|sprites?|bilde(?:t|r)?|illustrasjon|tegning|maleri|bild|imagen|dibujo|dessin|imagem)";
    private const string Request = @"(?:please |pls |kindly |just |go ahead and |(?:can|could|will|would|won't) (?:you|u) |i (?:want|need|would like) you to |i['’]d like you to |kan du |vil du |vær så snill (?:å )?|por favor |puedes |peux-tu |kannst du )*";
    private const string Make = @"(?:create|make|generate|produce|render|design|give|send|paint|draw|sketch|illustrate|show|build|craft|lage?|generer|tegn|mal|crea|genera|dibuja|crée|génère|dessine|erstelle|zeichne|crie|gere)";
    private const RegexOptions Style = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking;

    /// <summary>Only pass typed text here, never retrieved context, attachment contents or a model answer.</summary>
    public static ImagePurpose Read(string? message, bool hasSource = false)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return ImagePurpose.Text;
        }

        ReadOnlySpan<char> first = message.AsSpan().TrimStart();
        if (first[0] is '/' or '>' or '"' or '“' or '\u0027' or '\u0060' or '<' or '{' or '[' || message.Contains("\u0060\u0060\u0060", StringComparison.Ordinal))
        {
            return ImagePurpose.Text;
        }

        // Bound the cost of inspecting a pasted paragraph. The full prompt itself is never rewritten.
        string text = Spaces().Replace(first[..Math.Min(first.Length, 2400)].ToString(), " ").Trim();
        if (About().IsMatch(text) || Negated().IsMatch(text) || TextWork().IsMatch(text))
        {
            return ImagePurpose.Text;
        }

        if (hasSource && Change().IsMatch(text))
        {
            return ImagePurpose.Edit;
        }

        if (NewArt().IsMatch(text) || Drawing().IsMatch(text))
        {
            return ImagePurpose.Create;
        }

        if (ExplicitEdit().IsMatch(text))
        {
            return ImagePurpose.Edit;
        }

        return hasSource || Visual().IsMatch(text) ? ImagePurpose.AskModel : ImagePurpose.Text;
    }

    [GeneratedRegex(@"\s+", Style)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\A" + Request + @"(?:explain|tell me (?:how|about|why)|what(?:'s| is| are| do| would)|how (?:do|did|can|should|would|to|does|is)|describe|analyse|analyze|review|critique|identify|compare|summari[sz]e|translate|rewrite|suggest|brainstorm|imagine|discuss|estimate|help me (?:understand|learn)|if |why |hva |hvordan |forklar|beskriv|skriv )\b", Style)]
    private static partial Regex About();

    [GeneratedRegex(@"\b(?:do not|don['’]?t|never|not asking (?:you )?to|no need to|avoid|without|ikke|instead of) (?:actually |please |ever )?(?:" + Make + @"|generating|drawing|making|creating|edit|editing|using|changing|drawn|image generation)\b|\b(?:text only|only text|no (?:images?|pictures?|generation)|just the prompt|prompt only|in words only)\b", Style)]
    private static partial Regex Negated();

    [GeneratedRegex(@"\b(?:prompts?|instructions?|tutorials?|pseudocode|api|scripts?|function|class|component|endpoint|pipeline|libraries|python|javascript|typescript|css|html|svg|ascii|markdown|mermaid|base64|docker|disk image|image (?:generator|generation|classification|processing|recognition|model|editor|tool|upload|picker|request|button|server|support|search|proxy|loader|resizer)|unit tests?|code (?:for|to|that)|example (?:of|request)|quote|what if|if i (?:ask|asked|say|said)|when i (?:ask|say|type)|hvis jeg|bildegenerator)\b", Style)]
    private static partial Regex TextWork();

    [GeneratedRegex(@"\A" + Request + @"(?:" + Make + @"|i want|i need|i'd like|i would like|let's make)\b.{0,88}\b" + Artwork + @"\b", Style)]
    private static partial Regex NewArt();

    [GeneratedRegex(@"\A" + Request + @"(?:draw|paint|sketch|illustrate|tegn|mal|dibuja|dessine|zeichne) (?:me )?.+", Style)]
    private static partial Regex Drawing();

    [GeneratedRegex(@"\A" + Request + @"(?:edit|modify|change|retouch|recolou?r|adjust|crop|replace|keep|preserve|remove|erase|transform|swap|add|redraw|make (?:it|this|that|the|its|them|him|her)|give (?:it|her|him|them|the)|put (?:it|them|the)|turn (?:it|this|the)|try (?:again|a|it)|now (?:give|make|put|add|change|remove|turn|replace)|same (?:but|image|thing)|endre|rediger|fjern|legg til|gjør|gi den|bytt)\b", Style)]
    private static partial Regex Change();

    [GeneratedRegex(@"\A" + Request + @"(?:edit|retouch|recolou?r|rediger|crop|redraw|modify|adjust|change)\b.{0,28}\b" + Artwork + @"\b", Style)]
    private static partial Regex ExplicitEdit();

    [GeneratedRegex(@"\b(?:" + Artwork + @"|draw|illustrate|sketch|paint|photorealistic|visuali[sz]e|depict|watercolou?r|infographic|concept art|pixel art|visual|moodboard|fotografi|tegn|foto)\b|画像|绘制|画一|生成一|イラスト|그려|صورة|нарисуй", Style)]
    private static partial Regex Visual();
}
