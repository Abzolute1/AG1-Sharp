using Ag1.Desktop.Presentation.Preview;

namespace Ag1.Desktop.Tests.Preview;

/// <summary>
/// The preview's whole-window choice (P9.0b, plan revision 179): kept for each workspace the owner chose it in, read again at the next
/// start, and a file the desktop did not write gives no choice it did not make.
/// </summary>
public sealed class PreviewWidthTests
{
    [Fact]
    public void The_whole_window_is_kept_for_the_workspace_it_was_chosen_in_and_given_back_when_turned_off()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ag1s-preview-width-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)));
        string file = PreviewWidth.FileIn(folder);
        try
        {
            PreviewWidth first = PreviewWidth.Load(file);
            Assert.False(first.IsWide("ws_a"));
            first.Set("ws_a", wide: true);
            first.Set("ws_b", wide: true);
            first.Set("ws_b", wide: false);

            PreviewWidth again = PreviewWidth.Load(file);
            Assert.True(again.IsWide("ws_a"));
            Assert.False(again.IsWide("ws_b"));
            Assert.False(again.IsWide(null));
            Assert.Equal("ws_a\n", File.ReadAllText(file));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_line_that_is_no_workspace_id_is_ignored_and_only_the_newest_choices_are_kept()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ag1s-preview-width-" + Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)));
        string file = PreviewWidth.FileIn(folder);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, "ws_a\n../x\nws a\n\nws_a\n" + new string('w', 65) + "\n");
            PreviewWidth read = PreviewWidth.Load(file);
            Assert.True(read.IsWide("ws_a"));
            Assert.False(read.IsWide("../x"));

            read.Set("../y", wide: true);
            for (int index = 0; index < PreviewWidth.MostKept; index++)
            {
                read.Set("ws_" + index, wide: true);
            }

            PreviewWidth kept = PreviewWidth.Load(file);
            Assert.False(kept.IsWide("ws_a"));
            Assert.False(kept.IsWide("../y"));
            Assert.True(kept.IsWide("ws_0") && kept.IsWide("ws_" + (PreviewWidth.MostKept - 1)));
            Assert.Equal(PreviewWidth.MostKept, File.ReadAllLines(file).Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
