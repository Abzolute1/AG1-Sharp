using Ag1.Security.Windows.Launching;

namespace Ag1.Security.Windows.Tests.Launcher;

/// <summary>
/// The data folder's longest path (the second live campaign of 2026-12-04, row D-P8-84): a contained process's temporary folder lies 140
/// characters below the data folder, and is kept at most 240 characters long, under the 260 past which Windows PowerShell hangs. That the
/// depth is what Windows really gives a child is proved in <see cref="EnvironmentTests"/>.
/// </summary>
public sealed class SandboxTempTests
{
    [Fact]
    public void The_temporary_folder_lies_140_characters_below_the_data_folder_which_may_have_at_most_100()
    {
        Assert.Equal((140, 100), (SandboxTemp.Depth, SandboxTemp.MaxDataChars));
    }

    [Fact]
    public void A_data_folder_of_100_characters_is_accepted_and_one_of_101_is_refused_in_one_sentence()
    {
        string root = Path.GetPathRoot(Path.GetTempPath())!;
        string longest = root + new string('a', SandboxTemp.MaxDataChars - root.Length);
        string over = longest + "b";

        Assert.Null(SandboxTemp.Refusal(longest));
        Assert.Null(SandboxTemp.Refusal(longest + Path.DirectorySeparatorChar));
        Assert.Equal("The data folder's path has 101 characters and programs in the sandbox stop working when it has more than 100, so choose a data folder with a shorter path.", SandboxTemp.Refusal(over));
    }
}
