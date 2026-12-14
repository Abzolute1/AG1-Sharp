using System.Collections.Frozen;

namespace Ag1.Desktop.Presentation.Text;

/// <summary>
/// What <see cref="CodeHighlighter"/> knows of a language: its keywords, its comments, its strings, and whether it is markup.
/// The common languages of a coding model's answers are here by their usual fence names; any other is plain text.
/// </summary>
internal sealed class CodeLanguage
{
    private static readonly string[] CStyleComments = ["//"];
    private static readonly (string, string)[] CStyleBlocks = [("/*", "*/")];
    private static readonly string[] HashComments = ["#"];

    private static readonly CodeLanguage CSharp = new(
        "abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach get goto if implicit in init int interface internal is lock long namespace new null object operator out override params partial private protected public readonly record ref required return sbyte sealed set short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile when where while with yield",
        CStyleComments,
        CStyleBlocks,
        "\"'",
        ["\"\"\""]);

    private static readonly CodeLanguage Script = new(
        "abstract any as async await boolean break case catch class const constructor continue debugger declare default delete do else enum export extends false finally for from function get if implements import in instanceof interface let namespace never new null number of private protected public readonly return set static string super switch this throw true try type typeof undefined unknown var void while with yield",
        CStyleComments,
        CStyleBlocks,
        "\"'",
        ["`"]);

    private static readonly CodeLanguage Python = new(
        "False None True and as assert async await break case class continue def del elif else except finally for from global if import in is lambda match nonlocal not or pass raise return self try while with yield",
        HashComments,
        [],
        "\"'",
        ["\"\"\"", "'''"]);

    private static readonly CodeLanguage Shell = new(
        "alias case cd do done echo elif else esac exit export false fi for function if in local return set source then true unset until while",
        HashComments,
        [],
        "\"'",
        [],
        dashedWords: true);

    private static readonly CodeLanguage PowerShell = new(
        "begin break catch class continue data do dynamicparam else elseif end enum eq exit filter finally for foreach function ge gt if in le like lt match ne not or and param process return switch throw trap try until using while",
        HashComments,
        [("<#", "#>")],
        "\"'",
        [],
        ignoreCase: true,
        dashedWords: true);

    private static readonly CodeLanguage CFamily = new(
        "abstract auto bool break case catch char class const constexpr continue default delete do double else enum explicit extends extern false final float for fun func go if impl implements import inline int interface let long loop match mod mut namespace new nil nullptr object override package private protected pub public register return self short signed sizeof static struct super switch template this throw throws trait true try type typedef typename union unsigned use using val var virtual void volatile when where while",
        CStyleComments,
        CStyleBlocks,
        "\"'",
        []);

    private static readonly CodeLanguage Json = new("true false null", CStyleComments, CStyleBlocks, "\"", []);

    private static readonly CodeLanguage Yaml = new("true false null yes no on off", HashComments, [], "\"'", [], dashedWords: true);

    private static readonly CodeLanguage Sql = new(
        "add all alter and as asc begin by case commit create default delete desc distinct drop else end exists foreign from group having in index inner insert into is join key left like limit not null offset on or order outer primary references right rollback select set table then union update values when where with",
        ["--"],
        CStyleBlocks,
        "'\"",
        [],
        ignoreCase: true);

    private static readonly CodeLanguage Css = new("important", [], CStyleBlocks, "\"'", [], dashedWords: true);

    private static readonly CodeLanguage Docker = new("add arg cmd copy entrypoint env expose from label run shell user volume workdir as", HashComments, [], "\"'", [], ignoreCase: true);

    private static readonly CodeLanguage Markup = new(string.Empty, [], [("<!--", "-->")], "\"'", [], ignoreCase: false, markup: true);

    private static readonly CodeLanguage Plain = new(string.Empty, [], [], string.Empty, []);

    private static readonly FrozenDictionary<string, CodeLanguage> ByName = new Dictionary<string, CodeLanguage>(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = CSharp,
        ["cs"] = CSharp,
        ["c#"] = CSharp,
        ["javascript"] = Script,
        ["js"] = Script,
        ["jsx"] = Script,
        ["typescript"] = Script,
        ["ts"] = Script,
        ["tsx"] = Script,
        ["mjs"] = Script,
        ["python"] = Python,
        ["py"] = Python,
        ["bash"] = Shell,
        ["sh"] = Shell,
        ["shell"] = Shell,
        ["zsh"] = Shell,
        ["console"] = Shell,
        ["powershell"] = PowerShell,
        ["ps1"] = PowerShell,
        ["pwsh"] = PowerShell,
        ["ps"] = PowerShell,
        ["c"] = CFamily,
        ["h"] = CFamily,
        ["cpp"] = CFamily,
        ["c++"] = CFamily,
        ["hpp"] = CFamily,
        ["java"] = CFamily,
        ["kotlin"] = CFamily,
        ["kt"] = CFamily,
        ["rust"] = CFamily,
        ["rs"] = CFamily,
        ["go"] = CFamily,
        ["golang"] = CFamily,
        ["swift"] = CFamily,
        ["json"] = Json,
        ["jsonc"] = Json,
        ["json5"] = Json,
        ["yaml"] = Yaml,
        ["yml"] = Yaml,
        ["toml"] = Yaml,
        ["ini"] = Yaml,
        ["sql"] = Sql,
        ["css"] = Css,
        ["scss"] = Css,
        ["less"] = Css,
        ["dockerfile"] = Docker,
        ["docker"] = Docker,
        ["xml"] = Markup,
        ["html"] = Markup,
        ["xaml"] = Markup,
        ["svg"] = Markup,
        ["csproj"] = Markup,
        ["props"] = Markup,
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private CodeLanguage(string keywords, string[] lineComments, (string Open, string Close)[] blockComments, string quotes, string[] longQuotes, bool ignoreCase = false, bool markup = false, bool dashedWords = false)
    {
        StringComparer comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        Keywords = keywords.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(comparer);
        LineComments = lineComments;
        BlockComments = blockComments;
        Quotes = quotes;
        LongQuotes = longQuotes;
        IsMarkup = markup;
        DashedWords = dashedWords;
        IsPlain = keywords.Length == 0 && lineComments.Length == 0 && blockComments.Length == 0 && quotes.Length == 0;
    }

    public FrozenSet<string> Keywords { get; }

    public IReadOnlyList<string> LineComments { get; }

    public IReadOnlyList<(string Open, string Close)> BlockComments { get; }

    public string Quotes { get; }

    /// <summary>Strings that may run over lines: Python's triple quotes, C#'s raw strings, JavaScript's templates.</summary>
    public IReadOnlyList<string> LongQuotes { get; }

    public bool IsMarkup { get; }

    /// <summary>Whether a word may hold a dash, as PowerShell's commands and CSS's properties do.</summary>
    public bool DashedWords { get; }

    public bool IsPlain { get; }

    /// <summary>The language a fence names, or plain text for one it does not know.</summary>
    public static CodeLanguage Of(string name) => ByName.TryGetValue(name ?? string.Empty, out CodeLanguage? language) ? language : Plain;
}
