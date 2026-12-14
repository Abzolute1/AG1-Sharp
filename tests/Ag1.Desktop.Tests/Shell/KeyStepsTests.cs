using Ag1.Desktop.Presentation.Design;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The keyboard of v11's small menus and the effort slider (stage D), as the views follow it: Up and Down move one row and wrap, Home
/// and End go to the ends, 1 to 9 choose the numbered rows; the slider's Left and Right (and Down and Up) move one stop and stop at its
/// ends, Home and End go there, and a click picks the nearest stop.
/// </summary>
public sealed class KeyStepsTests
{
    [Theory]
    [InlineData(0, "Down", 1)]
    [InlineData(4, "Down", 0)]
    [InlineData(-1, "Down", 0)]
    [InlineData(0, "Up", 4)]
    [InlineData(3, "Up", 2)]
    [InlineData(2, "Home", 0)]
    [InlineData(2, "End", 4)]
    public void A_menus_keys_move_one_row_and_wrap(int from, string key, int to) => Assert.Equal(to, KeySteps.MenuMove(from, 5, key));

    [Fact]
    public void Other_keys_do_not_move_and_an_empty_menu_takes_none()
    {
        Assert.Null(KeySteps.MenuMove(1, 5, "Left"));
        Assert.Null(KeySteps.MenuMove(0, 0, "Down"));
        Assert.Null(KeySteps.SliderMove(0, 0, "Right"));
        Assert.Null(KeySteps.SliderMove(1, 5, "Tab"));
    }

    [Theory]
    [InlineData(2, "Right", 3)]
    [InlineData(2, "Up", 3)]
    [InlineData(2, "Left", 1)]
    [InlineData(2, "Down", 1)]
    [InlineData(4, "Right", 4)]
    [InlineData(0, "Left", 0)]
    [InlineData(2, "Home", 0)]
    [InlineData(1, "End", 4)]
    public void The_sliders_keys_move_one_stop_and_stop_at_its_ends(int from, string key, int to) => Assert.Equal(to, KeySteps.SliderMove(from, 5, key));

    [Fact]
    public void Number_keys_choose_the_numbered_rows_from_one_to_nine()
    {
        Assert.Equal((0, 8, 2), (KeySteps.Number("Number1"), KeySteps.Number("Number9"), KeySteps.Number("NumberPad3")));
        Assert.Null(KeySteps.Number("Number0"));
        Assert.Null(KeySteps.Number("A"));
    }

    [Fact]
    public void A_click_picks_the_nearest_of_the_models_own_stops()
    {
        // Three stops on a track from 8 to 208: 8, 108 and 208.
        Assert.Equal((0, 0, 1, 1, 2, 2), (KeySteps.NearestStop(-20, 8, 208, 3), KeySteps.NearestStop(50, 8, 208, 3), KeySteps.NearestStop(60, 8, 208, 3), KeySteps.NearestStop(150, 8, 208, 3), KeySteps.NearestStop(160, 8, 208, 3), KeySteps.NearestStop(400, 8, 208, 3)));
        Assert.Equal(108, KeySteps.StopAt(1, 3, 8, 208));
        Assert.Equal(0, KeySteps.NearestStop(100, 8, 208, 1));
    }
}
