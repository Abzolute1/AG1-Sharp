using Ag1.Desktop.Presentation.Shell;
using Ag1.Desktop.Tests.Support;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// The window's places for the top bar's back and forward (v11, D19): a page or a chosen session leaves a place behind, back
/// returns to it with its session, forward undoes a back, and a session the Host no longer lists is skipped. The sessions are
/// test data, built by hand.
/// </summary>
public sealed class NavigationTests
{
    [Fact]
    public async Task Back_and_forward_walk_the_pages_and_sessions_the_window_showed()
    {
        await using var shell = new ShellViewModel(new FakeNoHostConnector(), new InlineUi(), "test-desktop");
        SessionItem first = Row("ses_1");
        SessionItem second = Row("ses_2");
        shell.Sessions.Add(first);
        shell.Sessions.Add(second);
        var navigation = new Navigation(shell);
        Assert.False(navigation.CanGoBack || navigation.CanGoForward);

        navigation.Open(first);
        navigation.Show("settings");
        navigation.Open(second);
        Assert.Equal((string.Empty, second, true, false), (navigation.Page, shell.SelectedSession, navigation.CanGoBack, navigation.CanGoForward));

        navigation.Back();
        Assert.Equal(("settings", first), (navigation.Page, shell.SelectedSession));
        navigation.Back();
        Assert.Equal((string.Empty, first, true), (navigation.Page, shell.SelectedSession, navigation.CanGoForward));
        navigation.Forward();
        Assert.Equal(("settings", first), (navigation.Page, shell.SelectedSession));

        // A new place forgets what forward held.
        navigation.Show("models");
        Assert.False(navigation.CanGoForward);
    }

    [Fact]
    public async Task A_session_chosen_in_the_list_leaves_a_place_and_one_the_Host_no_longer_lists_is_skipped()
    {
        await using var shell = new ShellViewModel(new FakeNoHostConnector(), new InlineUi(), "test-desktop");
        SessionItem first = Row("ses_1");
        SessionItem second = Row("ses_2");
        shell.Sessions.Add(first);
        shell.Sessions.Add(second);
        var navigation = new Navigation(shell);

        shell.SelectedSession = first;
        shell.SelectedSession = second;
        shell.SelectedSession = second with { State = "active" };
        Assert.True(navigation.CanGoBack);

        shell.Sessions.Remove(first);
        navigation.Back();

        // Nothing listed to go back to: the window stays where it is.
        Assert.Equal(second, shell.SelectedSession);
        Assert.False(navigation.CanGoBack);
    }

    [Fact]
    public async Task The_back_list_keeps_its_depth()
    {
        await using var shell = new ShellViewModel(new FakeNoHostConnector(), new InlineUi(), "test-desktop");
        var navigation = new Navigation(shell);

        for (int place = 0; place < Navigation.Depth + 10; place++)
        {
            navigation.Show(place % 2 == 0 ? "settings" : "models");
        }

        int backs = 0;
        while (navigation.CanGoBack)
        {
            navigation.Back();
            backs++;
        }

        Assert.Equal(Navigation.Depth, backs);
    }

    private static SessionItem Row(string id) => new(id, "wsp_test", "active", Tainted: false, Mode: null, Run: "idle", WorkspaceName: "notes");
}
