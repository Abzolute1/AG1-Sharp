using System.Text;
using Ag1.Testing;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>A path text built by a seeded choice from pieces models write, and whether the path is optional (audit T8).</summary>
/// <param name="Text">The path text.</param>
/// <param name="Optional">Whether the tool may go without the path.</param>
public sealed record PathCase(string Text, bool Optional)
{
    /// <summary>The workspace root the cases are made for.</summary>
    public const string Root = @"C:\work\app";

    private static readonly string[] Pieces =
    [
        Root, Root.ToUpperInvariant(), Root.Replace('\\', '/'), @"\\?\" + Root, "/c/work/app", @"C:\work\app2", @"C:\work", @"D:\work\app", "C:", "c:",
        "src", "a.cs", "..", ".", string.Empty, "ws:", "/", "\\", "//", "a:b", "CON", "x ", "x.", "~", "%TEMP%", @"\\server\share", "*", "?", "\t",
    ];

    /// <summary>The case of one seed.</summary>
    public static PathCase From(int seed)
    {
        var random = new SeededRandomSource((ulong)seed);
        int count = random.NextInt(1, 6);
        var text = new StringBuilder();
        for (int index = 0; index < count; index++)
        {
            text.Append(random.Pick(Pieces));
            if (random.Chance(2, 3))
            {
                text.Append(random.Pick(["/", "\\", string.Empty]));
            }
        }

        return new PathCase(text.ToString(), random.Chance(1, 2));
    }
}
