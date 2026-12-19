using System.Text.RegularExpressions;

namespace Ag1.Domain.Providers;

/// <summary>
/// Only the owner's current words can require a picture. Uncertain requests are left to
/// the model. Quoted examples, commands, questions about images and text deliverables
/// must never force an image call. This decision is independent of provider permission.
/// </summary>
public static partial class ImageIntent
{
    private const string Artwork = @"(?:images?|pictures?|photos?|photographs?|illustrations?|paintings?|drawings?|portraits?|wallpapers?|renders?|infographics?|headshots?"
        + @"|cartoons?|mockups?|collages?|watercolou?rs?|oil paintings?|book covers?|artwork|posters?|logos?|icons?|sketch(?:es)?|concept art|cover art"
        + @"|art prints?|banners?|avatars?|thumbnails?|stickers?|sprites?|bilde(?:t|r)?|illustrasjon|tegning|maleri|bild|imagen|dibujo|dessin|imagem|foto"
        + @"|immagine|gemälde)";
    private const string Request = @"(?:hey[,!]? |hi[,!]? |ok(?:ay)?[,]? |now |please[,]? |pls |plz |kindly |just |go ahead and |(?:can|could|will|would|won't) (?:you|u) |i (?:want"
        + @"|need|would like) you to |i['’]d like you to |kan du |vil du |vær så snill (?:å )?|por favor |puedes |peux-tu |kannst du )*";
    private const string Make = @"(?:create|make|generate|produce|recreate|imagine|render|design|give|send|paint|draw|sketch|illustrate|show|build|craft|lage?|generer|gi meg"
        + @"|tegn|mal|crea|genera|dibuja|crée|génère|dessine|erstelle|zeichne|crie|gere|disegna|desenha|pinta)";
    private const RegexOptions Style = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture | RegexOptions.NonBacktracking;

    /// <summary>Only pass typed text here, never retrieved context, attachment contents or a model answer.</summary>
    public static ImagePurpose Read(string? message, bool hasSource = false)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return ImagePurpose.Text;
        }

        ReadOnlySpan<char> first = message.AsSpan().TrimStart();
        if (first.Length > 4000 || first[0] is '/' or '>' or '"' or '“' or '\u0027' or '\u0060' or '<' or '{' or '[' || message.Contains("\u0060\u0060\u0060", StringComparison.Ordinal))
        {
            return ImagePurpose.Text;
        }

        // Bound the cost of inspecting a pasted paragraph. The full prompt itself is never rewritten.
        string text = Spaces().Replace(first.ToString(), " ").Trim();
        // A correction like “No, make their arm robotic” still refers to the last answer.
        // Never strip a bare “no”: “no images” is an instruction to stay in text.
        string correction = Correction().Replace(text, string.Empty);
        if (correction.StartsWith("no ", StringComparison.OrdinalIgnoreCase) && Change().IsMatch(correction[3..]))
        {
            correction = correction[3..];
        }

        if (hasSource || PersonalEdit().IsMatch(correction))
        {
            text = correction;
        }

        if (About().IsMatch(text) || Negated().IsMatch(text) || TextWork().IsMatch(text) || Meta().IsMatch(text))
        {
            return ImagePurpose.Text;
        }

        if (PersonalEdit().IsMatch(text) || hasSource && (Change().IsMatch(text) || FollowUp().IsMatch(text)))
        {
            return ImagePurpose.Edit;
        }

        if (NewArt().IsMatch(text) || Drawing().IsMatch(text) || Direct().IsMatch(text))
        {
            return ImagePurpose.Create;
        }

        if (ExplicitEdit().IsMatch(text))
        {
            return ImagePurpose.Edit;
        }

        return Visual().IsMatch(text) || Suggestion().IsMatch(text) ? ImagePurpose.AskModel : ImagePurpose.Text;
    }

    /// <summary>Only short remarks and questions about an existing picture keep it current across a text reply.</summary>
    public static bool DiscussesPicture(string? message)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 320)
        {
            return false;
        }

        string text = Spaces().Replace(message, " ").Trim();
        return !TextWork().IsMatch(text) && !Meta().IsMatch(text) && !Negated().IsMatch(text)
            && !text.Contains('<', StringComparison.Ordinal) && PictureRemark().IsMatch(text);
    }

    [GeneratedRegex(@"\A(?:(?:looks? (?:good|great|nice)|nice|thanks|that['’]s (?:good|nice|great|better)|i like (?:this|it)|perfect|great|takk)[.! ]*$"
        + @"|(?:what|where|why|which|who|how|is|does|can you (?:tell|see|describe)|describe|analy[sz]e|hva|hvordan|beskriv)\b.{0,120}\b(?:wearing|colou?r|clothes"
        + @"|shirt|sleeves?|eyes?|hair|face|background|lighting|photo|picture|image|portrait|outfit|expression|looking|standing|holding|bildet|farge|klær)\b)", Style)]
    private static partial Regex PictureRemark();

    [GeneratedRegex(@"\s+", Style)]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\A(?:(?:(?:no|nope|nah|not quite|actually|instead|nei|nein|non)[,!.:–—-]+|(?:actually|instead|wait|please|i meant|i mean|just|nope|nei|heller|no (?:please |just )?(?:i meant|i mean))\b[,.:]?)\s+)+", Style)]
    private static partial Regex Correction();

    [GeneratedRegex(@"\A" + Request + @"(?:explain|tell me (?:how|about|why)|write|read|copy|print|debug|test|build a (?:web|mobile|desktop)|search|find|download|list|show me how"
        + @"|could i|can i|where|when|who|what(?:'s| is| are| do| would| if)?|how (?:do|did|can|should|would|to|does|is)|describe|analyse|analyze|review"
        + @"|critique|identify|compare|summari[sz]e|translate|rewrite|suggest|brainstorm|discuss|estimate|help me (?:understand|learn)|if|why|hva|hvordan"
        + @"|forklar|beskriv|skriv|por qué|cómo|explica|écris|explique|was ist|wie kann|erkläre)\b", Style)]
    private static partial Regex About();

    [GeneratedRegex(@"\b(?:do not|don['’]?t|never|not asking (?:you )?to|no need to|avoid|ikke|instead of|rather than|no quiero|ne pas|nicht) (?:actually |please "
        + @"|ever |automatically |really )*(?:" + Make + @"|generating|drawing|making|creating|edit|editing|using|changing|drawn|image generation)\b|\b(?:no (?:generes?|crees?|dibujes?|hagas?)|without (?:generating|making|drawing|creating"
        + @"|rendering) (?:a |an |any )?(?:picture|image|art|one)|text[- ]only|only text|no (?:images?|pictures?|generation)|just (?:the prompt|describe"
        + @"|explain)|prompt only|in words only|in text|not an? (?:image|picture)|not yet|do nothing|never mind|don['’]t (?:do (?:it|that)"
        + @"|use the image tool)|do not (?:do (?:it|that)|use the image tool))\b", Style)]
    private static partial Regex Negated();

    [GeneratedRegex(@"\b(?:prompts?|instructions?|tutorials?|pseudocode|api|scripts?|functions?|classes|components?|endpoints?|pipelines?|libraries|javascript"
        + @"|typescript|css|html|svg|ascii|markdown|mermaid|base64|docker|disk image|iso image|image (?:generators?|generation|classification|processing"
        + @"|recognition|models?|editors?|tools?|uploads?|picker|requests?|buttons?|servers?|support|search|proxy|loader|resizer|rendering|input|output"
        + @"|handling|settings|integration|feature|viewers?|bar|menu)|(?:unit )?tests?|code (?:for|to|that)|example (?:of|request)|quote|what if"
        + @"|if i (?:ask|asked|say|said)|when i (?:ask|say|type)|hvis jeg|bildegenerator|pull request|unit test|code changes?|commits?|repo(?:sitory)?"
        + @"|app settings|logging|source code|bugs?|packages?|dependencies|documentation|broken links?|changelog|a plan|release notes|background (?:task|process|worker|thread)s?"
        + @"|email address|passwords?|my account|profile settings|system prompt|calendar|shopping list|todo list|to-do list|meeting|reminder|git (?:status|diff))\b", Style)]
    private static partial Regex TextWork();

    [GeneratedRegex(@"\b(?:draw (?:a (?:conclusion|comparison|parallel|distinction|card|number)|from|attention|the line|up)|paint (?:a picture (?:with words"
        + @"|in words)|the town)|run (?:the )?(?:build|suite|command)|write (?:me )?(?:a |the )?(?:poem|description|story|plan|guide|report|song|caption"
        + @"|list|text|article|email)|(?:file|folder|git|ui|ux|settings|package|command|button|dropdown|feature|sidebar|toolbar|textbox|popup|app|composer"
        + @"|window|harness|codebase|repo|config|bug|install|dependencies|patch|readme|regex|regexes|log|database|migration|web page|website) (?:for|in"
        + @"|that|with|to)|(?:fix|update|change|add|remove|implement|modify|create|make|build|improve) (?:a |an |the )?(?:ui|ux|app|harness|file|folder"
        + @"|setting|menu|toolbar|sidebar|button|feature|log|test|option|page|route|web ?site|code|repository|method|class|service|integration|model"
        + @"|support|version|component|command|window|commit|pr|branch|security)|(?:in|using|with) (?:python|code|words|text|c#|rust|java)|(?:can|could"
        + @"|are) you (?:able to |capable of )?(?:create|make|generate|draw) (?:images|pictures|photos)\??$)", Style)]
    private static partial Regex Meta();

    [GeneratedRegex(@"\A" + Request + @"(?:" + Make + @"|i want|i need|i['’]d like|i would like|let['’]s make|i want you to make|i['’]d love|gimme)\b[^.!?]{0,88}\b" + Artwork + @"\b", Style)]
    private static partial Regex NewArt();

    [GeneratedRegex(@"\A" + Request + @"(?:draw|paint|sketch|illustrate|tegn|mal|dibuja|dessine|zeichne|disegna|desenha|pinta) (?:me )?.+", Style)]
    private static partial Regex Drawing();

    [GeneratedRegex(@"\A" + Request + @"(?:an? |one |another |new |en |et |una? |une |ein |einen )?" + Artwork + @" (?:of|showing|featuring|depicting|av|de|d['’]|von|di|da)\b|\A(?:请|麻烦)?(?:帮我)?(?:生成一张|画一幅|画一张|绘制一幅)|\A(?:нарисуй|создай изображение|ارسم)\b", Style)]
    private static partial Regex Direct();

    [GeneratedRegex(@"\A" + Request + @"(?:edit|modify|change|retouch|recolou?r|adjust|crop|replace|preserve|remove|erase|transform|swap|add|redraw|darken|brighten|lighten|sharpen"
        + @"|make (?:it|this|that|its|them|him|her|his|their|my|our)|give (?:it|her|him|them|the|his|their|its)|put (?:it|them|the)|turn (?:it|this|the|his|her|their|its)|try (?:again|it)|can we (?:change|give|make|add|turn|remove)|i want (?:their|her|his|its|it|the same)|same (?:but"
        + @"|image|thing)|endre|rediger|fjern|legg til|gjør|gi den|bytt|cambia|modifica|quita|añade|ajoute|enlève|ändere)\b", Style)]
    private static partial Regex Change();

    // A portrait correction needs a real reference. “Make me a picture” still starts a new image.
    [GeneratedRegex(@"\A" + Request + @"(?:make me (?:have|wear|look|appear|into|younger|older|more|less)|put me (?:in|on|at)|dress (?:me|him|her|them)"
        + @"|give me (?:a |an )?(?:new |different )?(?:outfit|haircut|beard|jacket|shirt)|turn me into|swap (?:my|their|her|his)|show me wearing"
        + @"|(?:make|change|edit|keep|replace|retouch|preserve|leave|use) (?:my|our|his|her|their) (?:face|clothes|arm|hair|outfit|expression|eyes|features|shirt)"
        + @"|(?:make|turn|transform|use|edit|put|give|show) (?:this|the attached|the uploaded|my) (?:photo|picture|image|selfie|portrait) (?:into|as|look|more|of me|to|for|and|but))\b"
        + @"|\b(?:preserve|keep|don't change|maintain|leave) (?:my|the same|our|his|her|their) (?:facial features|identity|likeness|face|features)\b", Style)]
    private static partial Regex PersonalEdit();

    [GeneratedRegex(@"\A" + Request + @"(?:(?:make|keep|give|put|move|turn|leave|switch|use|try|blur) (?:the |those |that |this |same |its |him |her |it |them "
        + @"|everything ).{0,74}\b(?:bigger|larger|warmer|cooler|lighter|sharper|further|smaller|blue|red|green|golden|bright(?:er)?|dark(?:er)?|different"
        + @"|robotic|metallic|mechanical|bionic|arms?|eyes?|hair|face|clothes|background|wings?|colou?rs?|style|night|day|same|instead|more|less|change|remove|transparent|photorealistic)|(?:more|less) (?:realistic"
        + @"|contrast|saturation|light|colou?r|detail)|(?:a (?:little|bit) )?(?:brighter|darker|warmer|cooler|wider|closer|zoom (?:in|out))|(?:do|draw"
        + @"|paint|show|render) (?:it|that|the same|another version)|(?:same|this time)(?:,| )|(?:without|with) (?:the |a |more |less )?(?:background"
        + @"|wings?|hat|shadows?|clouds?|blue|red|text))\b", Style)]
    private static partial Regex FollowUp();

    [GeneratedRegex(@"\A" + Request + @"(?:make|generate|render|give me|show me|create|depict|visuali[sz]e|i(?:['’]d like| want| need)|lag|vis meg) (?:me )?(?:a |an |en |et "
        + @"|one )?.{0,110}(?:with |wearing |holding |standing |flying |sitting |in (?:a|an|the) |med |på |som |at sunset|cinematic|realistic|wings"
        + @"|background|sky|neon|lighting|in the style of)", Style)]
    private static partial Regex Suggestion();

    [GeneratedRegex(@"\A" + Request + @"(?:edit|retouch|recolou?r|rediger|crop|redraw|modify|adjust|change)\b.{0,28}\b" + Artwork + @"\b", Style)]
    private static partial Regex ExplicitEdit();

    [GeneratedRegex(@"\b(?:" + Artwork + @"|draw|illustrate|sketch|paint|photorealistic|visuali[sz]e|depict|watercolou?r|infographic|concept art|pixel art|visual|moodboard|fotografi|tegn"
        + @"|foto)\b|画像|绘制|画一|生成一|イラスト|그려|صورة|нарисуй", Style)]
    private static partial Regex Visual();
}
