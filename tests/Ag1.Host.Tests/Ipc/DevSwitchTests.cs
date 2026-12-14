using System.Runtime.InteropServices;
using Ag1.Contracts.Ipc;
using Ag1.Host.Tests.Support;
using Ag1.Hosting;

namespace Ag1.Host.Tests.Ipc;

/// <summary>
/// The AG1-dev switches are as if unset for the user's own default data directory, however it is spelled: each spelling below
/// reaches the owner's journal through a pipe of its own, as the pipe's name is a hash of the spelling. Every directory is a
/// stand-in in the test's own folder.
/// </summary>
public sealed partial class DevSwitchTests
{
    public static TheoryData<string> Spellings => ["plain", "trailing separator", "other case", "dot segments", "extended prefix", "junction", "short name"];

    [Theory]
    [MemberData(nameof(Spellings))]
    public void The_default_directory_in_any_spelling_is_the_default_and_turns_no_switch_on(string spelling)
    {
        using StandInProfile profile = StandInProfile.Create();
        string spelled = Spell(profile, spelling);

        Assert.True(DevSwitch.IsDefaultDirectory(spelled, profile.DefaultDirectory), spelled);
        Assert.False(DevSwitch.Honoured("1", spelled, profile.LocalApplicationData), spelled);
    }

    [Fact]
    public void The_short_spelling_is_another_spelling_unless_the_volume_keeps_no_short_names()
    {
        // Which of the two the short-name case above is: on a volume without 8.3 names it is the plain case again, and the
        // stand-in's own folder, whose name is longer than 8.3, has no short name either.
        using StandInProfile profile = StandInProfile.Create();
        bool spelledOtherwise = !string.Equals(ShortPath(profile.DefaultDirectory), profile.DefaultDirectory, StringComparison.OrdinalIgnoreCase);
        bool volumeHasNone = string.Equals(ShortPath(profile.Root), profile.Root, StringComparison.OrdinalIgnoreCase);

        Assert.True(spelledOtherwise ^ volumeHasNone);
    }

    [Fact]
    public void Another_directory_is_not_the_default_and_the_switch_is_on_only_for_1()
    {
        using StandInProfile profile = StandInProfile.Create();
        string elsewhere = profile.Elsewhere();
        string throughJunction = profile.Junction("to-elsewhere", elsewhere);

        Assert.False(DevSwitch.IsDefaultDirectory(elsewhere, profile.DefaultDirectory));
        Assert.False(DevSwitch.IsDefaultDirectory(throughJunction, profile.DefaultDirectory));
        Assert.False(DevSwitch.IsDefaultDirectory(profile.LocalApplicationData, profile.DefaultDirectory));
        Assert.True(DevSwitch.Honoured("1", elsewhere, profile.LocalApplicationData));
        Assert.False(DevSwitch.Honoured("true", elsewhere, profile.LocalApplicationData));
        Assert.False(DevSwitch.Honoured(null, elsewhere, profile.LocalApplicationData));
    }

    [Fact]
    public void A_default_directory_that_does_not_exist_yet_is_still_recognised_by_its_parent_and_name()
    {
        using StandInProfile profile = StandInProfile.Create(createDefault: false);
        string parentByJunction = profile.Junction("local-by-junction", profile.LocalApplicationData);

        Assert.False(Directory.Exists(profile.DefaultDirectory));
        Assert.True(DevSwitch.IsDefaultDirectory(profile.DefaultDirectory, profile.DefaultDirectory));
        Assert.True(DevSwitch.IsDefaultDirectory(profile.DefaultDirectory.ToUpperInvariant() + "\\", profile.DefaultDirectory));
        Assert.True(DevSwitch.IsDefaultDirectory(Path.Combine(parentByJunction, "ag1sharp"), profile.DefaultDirectory));
        Assert.True(DevSwitch.IsDefaultDirectory(Path.Combine(ShortPath(profile.LocalApplicationData), HostEnvironment.DefaultDirectoryName), profile.DefaultDirectory));
        Assert.False(DevSwitch.IsDefaultDirectory(Path.Combine(profile.LocalApplicationData, "Other"), profile.DefaultDirectory));
        Assert.False(DevSwitch.IsDefaultDirectory(profile.Elsewhere(), profile.DefaultDirectory));
        Assert.True(DevSwitch.Honoured("1", Path.Combine(profile.LocalApplicationData, "Other"), profile.LocalApplicationData));
    }

    [Fact]
    public void A_junction_to_nothing_is_not_known_not_to_be_the_default_so_it_turns_no_switch_on()
    {
        // A dangling junction could point at the default before the Host creates it: the switch stays off.
        using StandInProfile profile = StandInProfile.Create();
        string gone = profile.Elsewhere("gone");
        string dangling = profile.Junction("dangling", gone);
        Directory.Delete(gone);

        Assert.True(DevSwitch.IsDefaultDirectory(dangling, profile.DefaultDirectory));
        Assert.True(DevSwitch.IsDefaultDirectory(Path.Combine(dangling, "below"), profile.DefaultDirectory));
        Assert.False(DevSwitch.Honoured("1", dangling, profile.LocalApplicationData));
    }

    private static string Spell(StandInProfile profile, string spelling)
    {
        string plain = profile.DefaultDirectory;
        string parent = Path.GetDirectoryName(plain)!;
        return spelling switch
        {
            "plain" => plain,
            "trailing separator" => plain + "\\",
            "other case" => plain.ToUpperInvariant(),
            "dot segments" => Path.Combine(parent, ".", "..", Path.GetFileName(parent), ".", HostEnvironment.DefaultDirectoryName.ToLowerInvariant()),
            "extended prefix" => @"\\?\" + plain,
            "junction" => profile.Junction("default-by-junction", plain),
            "short name" => ShortPath(plain),
            _ => throw new ArgumentOutOfRangeException(nameof(spelling)),
        };
    }

    /// <summary>The short (8.3) spelling of an existing <paramref name="path"/>; the path itself on a volume that keeps no short names.</summary>
    private static string ShortPath(string path)
    {
        char[] buffer = new char[32_768];
        uint length = GetShortPathName(path, buffer, (uint)buffer.Length);
        Assert.True(length > 0 && length < buffer.Length, $"GetShortPathName failed with error {Marshal.GetLastPInvokeError()}");
        return new string(buffer, 0, (int)length);
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetShortPathNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetShortPathName(string longPath, [Out] char[] shortPath, uint size);
}
