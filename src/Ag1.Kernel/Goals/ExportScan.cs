using System.Text.RegularExpressions;

namespace Ag1.Kernel.Goals;

/// <summary>
/// Whether a JavaScript or TypeScript file exports a name (2026-12-10), read from its text without running it: an ES module's
/// <c>export function</c>, <c>class</c>, <c>const</c>, <c>let</c>, <c>var</c>, <c>type</c>, <c>interface</c> or <c>enum</c> of the
/// name, a name in an <c>export { }</c> list, or a CommonJS <c>exports.name =</c> or <c>module.exports = { name }</c>. A file that
/// re-exports everything of another (<c>export * from</c>) is taken to export it, as it may. Comments are not told apart: the scan
/// stops a plain omission, not a model set on deceiving it.
/// </summary>
internal static partial class ExportScan
{
    /// <summary>The extensions of files the scan reads.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".js", ".mjs", ".cjs", ".jsx", ".ts", ".mts", ".cts", ".tsx"];

    /// <summary>Whether <paramref name="path"/> is a file the scan reads.</summary>
    public static bool Reads(string path) => Extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether <paramref name="text"/> exports <paramref name="name"/>.</summary>
    public static bool Exports(string text, string name)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(name);
        if (ReExportsAll().IsMatch(text))
        {
            return true;
        }

        string escaped = Regex.Escape(name);
        string pattern =
            $@"\bexport\s+(?:default\s+)?(?:declare\s+)?(?:abstract\s+)?(?:async\s+)?(?:function\s*\*?|class|const|let|var|type|interface|enum)\s+{escaped}\b"
            + $@"|\bexport\s+(?:type\s+)?\{{[^}}]*\b{escaped}\b[^}}]*\}}"
            + $@"|\bexports\.{escaped}\s*="
            + $@"|\bmodule\.exports\s*=\s*\{{[^}}]*\b{escaped}\b";
        return Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
    }

    [GeneratedRegex(@"\bexport\s*\*\s*from\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex ReExportsAll();
}
