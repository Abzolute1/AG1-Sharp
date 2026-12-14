using System.Text;
using Ag1.Domain.Tools;

namespace Ag1.ToolHost.Strength;

/// <summary>
/// The sources a strength check may change, and every change each allows (2026-12-10): JavaScript (<c>.js</c>, <c>.mjs</c>, <c>.cjs</c>) the
/// copy holds, that no protected glob of the profile matches (its tests and configuration), outside <c>node_modules</c>, <c>dist</c>,
/// <c>build</c> and <c>coverage</c>, readable as UTF-8 and at most <see cref="MaxBytes"/>. When the goal's own writes changed some of them, the
/// changes are drawn from those alone, so that weak tests of code the goal never touched are not its failure; otherwise from all.
/// </summary>
internal sealed class StrengthSources
{
    /// <summary>The largest source changed, in bytes.</summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    private static readonly string[] Extensions = [".js", ".mjs", ".cjs"];
    private static readonly string[] Outputs = ["node_modules", "dist", "build", "coverage"];
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly Dictionary<string, (byte[] Bytes, bool Bom, string Text)> _files = new(StringComparer.Ordinal);

    private StrengthSources()
    {
    }

    /// <summary>How many source files could be changed: those of the goal's writes when it has any, otherwise all.</summary>
    public int Files => ByFile.Count;

    /// <summary>How many of them the goal's own writes changed; 0 when the changes are drawn from all sources.</summary>
    public int GoalFiles { get; private set; }

    /// <summary>Every change of each file the changes are drawn from.</summary>
    public List<IReadOnlyList<Mutation>> ByFile { get; } = [];

    /// <summary>How many places a change could be made in them.</summary>
    public int Sites => ByFile.Sum(static file => file.Count);

    /// <summary>The sources of <paramref name="copy"/> a change may be made in, drawn from <paramref name="focus"/> when any of them is one.</summary>
    public static StrengthSources Collect(ScratchCopy copy, IReadOnlyList<PathGlob> protect, IReadOnlyList<string>? focus)
    {
        var sources = new StrengthSources();
        var all = new List<IReadOnlyList<Mutation>>();
        foreach (string path in copy.Files.Where(path => Eligible(path, protect)))
        {
            if (Read(copy.PathOf(path)) is not { } read)
            {
                continue;
            }

            IReadOnlyList<Mutation> sites = MutationSites.Find(path, read.Text);
            if (sites.Count > 0)
            {
                sources._files[path] = read;
                all.Add(sites);
            }
        }

        var goal = new HashSet<string>((focus ?? []).Select(static path => path.Replace('\\', '/')), StringComparer.Ordinal);
        List<IReadOnlyList<Mutation>> written = [.. all.Where(file => goal.Contains(file[0].Path))];
        sources.GoalFiles = written.Count;
        sources.ByFile.AddRange(written.Count > 0 ? written : all);
        return sources;
    }

    /// <summary>Whether <paramref name="path"/> is a JavaScript source a change may be made in.</summary>
    public static bool Eligible(string path, IReadOnlyList<PathGlob> protect) =>
        Extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        && !path.Split('/').SkipLast(1).Any(static part => Outputs.Contains(part, StringComparer.OrdinalIgnoreCase))
        && !protect.Any(glob => glob.Matches(path));

    /// <summary>The text of a source as it was copied.</summary>
    public string TextOf(string path) => _files[path].Text;

    /// <summary>The bytes <paramref name="mutation"/> makes of its file: the copied text changed, in the file's own encoding.</summary>
    public byte[] Changed(Mutation mutation)
    {
        (_, bool bom, string text) = _files[mutation.Path];
        byte[] body = Strict.GetBytes(mutation.Apply(text));
        return bom ? [0xEF, 0xBB, 0xBF, .. body] : body;
    }

    /// <summary>The bytes of a source as it was copied.</summary>
    public byte[] Original(string path) => _files[path].Bytes;

    private static (byte[] Bytes, bool Bom, string Text)? Read(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (info.Length > MaxBytes)
            {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(file);
            bool bom = bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]);
            return (bytes, bom, Strict.GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0)));
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return null;
        }
    }
}
