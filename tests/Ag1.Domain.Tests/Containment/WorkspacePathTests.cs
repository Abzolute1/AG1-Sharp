using Ag1.Domain.Containment;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Tests.Containment;

/// <summary>The lexical rules of design spec §7.7 PA-2. They only refuse; passing them proves nothing about where a path leads.</summary>
public sealed class WorkspacePathTests
{
    public static TheoryData<string?, PathRefusal> Refused => new()
    {
        { null, PathRefusal.Empty },
        { string.Empty, PathRefusal.Empty },
        { @"\\server\share\x", PathRefusal.UncOrDevice },
        { "//server/share/x", PathRefusal.UncOrDevice },
        { @"\\?\C:\x", PathRefusal.UncOrDevice },
        { @"\\.\PhysicalDrive0", PathRefusal.UncOrDevice },
        { @"\x", PathRefusal.Rooted },
        { "/x", PathRefusal.Rooted },
        { @"\", PathRefusal.Rooted },
        { "C:x", PathRefusal.Rooted },
        { @"C:\x", PathRefusal.Rooted },
        { "c:/x", PathRefusal.Rooted },
        { "a//b", PathRefusal.EmptyComponent },
        { @"a\\b", PathRefusal.EmptyComponent },
        { "a/", PathRefusal.EmptyComponent },
        { ".", PathRefusal.DotComponent },
        { "..", PathRefusal.DotComponent },
        { "a/../b", PathRefusal.DotComponent },
        { "a/./b", PathRefusal.DotComponent },
        { @"..\x", PathRefusal.DotComponent },
        { "a:b", PathRefusal.Rooted },
        { "ab:c", PathRefusal.AlternateDataStream },
        { "dir/a:b", PathRefusal.AlternateDataStream },
        { "file.txt:stream", PathRefusal.AlternateDataStream },
        { "file.txt::$DATA", PathRefusal.AlternateDataStream },
        { "1:x", PathRefusal.AlternateDataStream },
        { "a*b", PathRefusal.ForbiddenCharacter },
        { "a?b", PathRefusal.ForbiddenCharacter },
        { "a\"b", PathRefusal.ForbiddenCharacter },
        { "a<b", PathRefusal.ForbiddenCharacter },
        { "a>b", PathRefusal.ForbiddenCharacter },
        { "a|b", PathRefusal.ForbiddenCharacter },
        { "a\u0001b", PathRefusal.ControlCharacter },
        { "a\tb", PathRefusal.ControlCharacter },
        { "a\nb", PathRefusal.ControlCharacter },
        { "a\0b", PathRefusal.ControlCharacter },
        { "a ", PathRefusal.TrailingDotOrSpace },
        { "a.", PathRefusal.TrailingDotOrSpace },
        { "...", PathRefusal.TrailingDotOrSpace },
        { "dir./x", PathRefusal.TrailingDotOrSpace },
        { "dir /x", PathRefusal.TrailingDotOrSpace },
        { "CON", PathRefusal.DeviceName },
        { "con", PathRefusal.DeviceName },
        { "Con.txt", PathRefusal.DeviceName },
        { "CON .txt", PathRefusal.DeviceName },
        { "NUL", PathRefusal.DeviceName },
        { "nul.tar.gz", PathRefusal.DeviceName },
        { "PRN", PathRefusal.DeviceName },
        { "aux", PathRefusal.DeviceName },
        { "COM1", PathRefusal.DeviceName },
        { "com9.log", PathRefusal.DeviceName },
        { "COM0", PathRefusal.DeviceName },
        { "LPT0", PathRefusal.DeviceName },
        { "lpt9", PathRefusal.DeviceName },
        { "COM\u00B9", PathRefusal.DeviceName },
        { "LPT\u00B3", PathRefusal.DeviceName },
        { "dir/AUX/x", PathRefusal.DeviceName },
        { new string('a', WorkspacePath.MaxComponentLength + 1), PathRefusal.ComponentTooLong },
        { new string('a', WorkspacePath.MaxLength), PathRefusal.ComponentTooLong },
        { new string('a', WorkspacePath.MaxLength + 1), PathRefusal.TooLong },
        { string.Join('/', Enumerable.Repeat("a", WorkspacePath.MaxComponents + 1)), PathRefusal.TooDeep },
    };

    [Theory]
    [InlineData("a", 1)]
    [InlineData("a/b", 2)]
    [InlineData(@"a\b", 2)]
    [InlineData(@"src/Ag1.Domain\Program.cs", 3)]
    [InlineData(".gitignore", 1)]
    [InlineData("..b", 1)]
    [InlineData("a.b.c", 1)]
    [InlineData("file name with spaces.txt", 1)]
    [InlineData("COM10", 1)]
    [InlineData("CONSOLE", 1)]
    [InlineData("NUL1", 1)]
    [InlineData("LPT", 1)]
    [InlineData("$Recycle.Bin", 1)]
    [InlineData("\u00FCber/\u540D\u524D.txt", 2)]
    public void A_plain_relative_path_is_accepted_and_split_into_components(string text, int components)
    {
        WorkspacePath path = WorkspacePath.Parse(text);

        Assert.Equal(components, path.Components.Count);
        Assert.Equal(text.Replace('/', '\\'), path.ToString(), StringComparer.Ordinal);
        Assert.True(WorkspacePath.TryParse(text, out WorkspacePath? parsed, out PathRefusal refusal));
        Assert.Equal(PathRefusal.None, refusal);
        Assert.Equal(path.Components, parsed.Components);
    }

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_path_that_breaks_a_rule_is_refused_with_that_rule(string? text, PathRefusal expected)
    {
        Assert.False(WorkspacePath.TryParse(text, out WorkspacePath? path, out PathRefusal refusal));
        Assert.Null(path);
        Assert.Equal(expected, refusal);

        WorkspacePathException error = Assert.Throws<WorkspacePathException>(() => WorkspacePath.Parse(text));
        Assert.Equal(expected, error.Refusal);
        Assert.Equal(ErrorCodes.PathRefused, error.Code);
        Assert.Equal(ErrorClass.Validation, error.Class);
    }

    [Fact]
    public void The_limits_themselves_are_accepted()
    {
        string longest = new('a', WorkspacePath.MaxComponentLength);
        string deepest = string.Join('/', Enumerable.Repeat("a", WorkspacePath.MaxComponents));

        Assert.Single(WorkspacePath.Parse(longest).Components);
        Assert.Equal(WorkspacePath.MaxComponents, WorkspacePath.Parse(deepest).Components.Count);
    }

    [Fact]
    public void Refusals_found_only_when_a_path_is_opened_have_their_own_codes()
    {
        Assert.Equal(ErrorCodes.PathRefusedReparsePoint, new WorkspacePathException(PathRefusal.ReparsePoint, "x").Code);
        Assert.Equal(ErrorCodes.PathRefusedAlias, new WorkspacePathException(PathRefusal.Alias, "x").Code);
        Assert.Equal(ErrorCodes.PathOutsideRoot, new WorkspacePathException(PathRefusal.OutsideRoot, "x").Code);
        Assert.Equal(ErrorClass.Containment, new WorkspacePathException(PathRefusal.OutsideRoot, "x").Class);
        Assert.Equal(PathRefusal.None, new WorkspacePathException(ErrorCodes.PathNotFound, "x").Refusal);
    }
}
