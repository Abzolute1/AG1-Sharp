using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// Settings → GitHub → Account, in each of its states: not connected (one sentence and one "Connect GitHub", other ways folded under it,
/// or, with neither AG1 Sharp's app nor the GitHub CLI, the two ways forward); connecting (the code large, already copied, GitHub's page
/// open again on demand, Cancel); connected (initials, name and login, how, what it may do, until when, Disconnect at the right, then
/// each account the app is installed on, or, installed on none, one sentence with the install page and Check again); and after a
/// disconnect, what is left on GitHub and where to remove it.
/// </summary>
internal static class GitHubAccountPart
{
    /// <summary>The account group for the state <paramref name="model"/> is in; <paramref name="token"/> is the pasted-token view, placed where it belongs.</summary>
    public static StackPanel Build(GitHubConnectionViewModel model, FrameworkElement token)
    {
        ArgumentNullException.ThrowIfNull(model);
        Detach(token);
        var group = new StackPanel();
        group.Children.Add(SettingsParts.Heading("Account"));
        if (model.Connecting is { } flow)
        {
            group.Children.Add(SettingsParts.Frame([Waiting(model, flow)]));
        }
        else if (model.Status is { Connected: true } status)
        {
            group.Children.Add(SettingsParts.Frame(Connected(model, status)));
        }
        else
        {
            NotConnected(model, token, group);
        }

        return group;
    }

    private static List<UIElement> Connected(GitHubConnectionViewModel model, GitHubStatusBody status)
    {
        var head = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 12, 16, 12) };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var tile = new Border { Style = SettingsParts.Style("Ag1SettingsTile"), VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = GitHubAccountWords.Initials(status), Style = SettingsParts.Style("Ag1TextLabel"), Foreground = SettingsParts.Brush("Ag1ForegroundBrush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, CharacterSpacing = 0 } };
        AutomationProperties.SetAccessibilityView(tile, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        head.Children.Add(tile);
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        words.Children.Add(new TextBlock { Text = GitHubAccountWords.AccountName(status), Style = SettingsParts.Style("Ag1SettingsName") });
        var how = new TextBlock { Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };
        SettingsParts.Dotted(how, [GitHubAccountWords.AccountLogin(status), GitHubAccountWords.ConnectedWith(status)]);
        words.Children.Add(how);
        foreach (string line in new[] { GitHubAccountWords.Clean(status.Permissions, string.Empty), model.Term })
        {
            if (line.Length > 0)
            {
                words.Children.Add(new TextBlock { Text = line, Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap });
            }
        }

        Grid.SetColumn(words, 1);
        head.Children.Add(words);
        var disconnect = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Disconnect", IsEnabled = model.CanChange, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetAutomationId(disconnect, "github.disconnect");
        AutomationProperties.SetName(disconnect, "Disconnect GitHub from AG1 Sharp; your other apps stay signed in");
        disconnect.Click += (_, _) => Faults.Run(() => model.DisconnectAsync(CancellationToken.None));
        Grid.SetColumn(disconnect, 2);
        head.Children.Add(disconnect);
        AutomationProperties.SetAutomationId(head, "github.account");
        AutomationProperties.SetName(head, GitHubAccountWords.AccountName(status) + ", " + GitHubAccountWords.ConnectedWith(status) + (model.Term.Length > 0 ? ", " + model.Term : string.Empty));
        var rows = new List<UIElement> { head };
        if (status.Problem is { Length: > 0 } problem)
        {
            rows.Add(Problem(model, GitHubAccountWords.Clean(problem, "GitHub no longer accepts this connection. Connect again.")));
        }

        GitHubLinkBody? install = GitHubAccountWords.InstallLink(status);
        if (model.NotInstalled)
        {
            rows.Add(NotInstalled(model, install));
        }

        foreach (GitHubInstallationBody installation in status.Installations ?? [])
        {
            rows.Add(SettingsParts.Setting(installation.Words, installation.AllRepositories ? "Every repository, now and later" : "Only the repositories chosen on GitHub", LinkButton(model, "Change on GitHub", installation.ChangePage, "github.installation." + installation.Account, "Change which repositories of " + installation.Account + " the app may use, on GitHub")));
        }

        if (install is not null && status.Installations is { Count: > 0 })
        {
            Button add = LinkButton(model, "Add an account on GitHub", install.Page, "github.install.more", GitHubAccountWords.Clean(install.Words, "Install AG1 Sharp's GitHub app on another account"));
            add.Style = SettingsParts.Style("Ag1SettingsQuiet");
            add.Margin = new Thickness(12, 4, 12, 8);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            rows.Add(add);
        }

        rows.AddRange(Links(model, status.Links?.Where(link => !ReferenceEquals(link, install)).ToList()));
        return rows;
    }

    private static void NotConnected(GitHubConnectionViewModel model, FrameworkElement token, StackPanel group)
    {
        GitHubStatusBody? status = model.Status;
        if (status?.Next is { Length: > 0 } next)
        {
            var left = new List<UIElement> { new TextBlock { Text = GitHubAccountWords.Clean(next, "AG1 Sharp no longer holds a sign-in for GitHub."), Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 12, 16, 12) } };
            left.AddRange(Links(model, status.Links));
            group.Children.Add(SettingsParts.Frame(left));
            group.Children.Add(new Border { Height = 12 });
        }

        Button? connect = null;
        if (model.PrimaryWay is not null)
        {
            connect = new Button { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = GitHubAccountWords.Connect, IsEnabled = model.CanChange };
            AutomationProperties.SetAutomationId(connect, "github.connect");
            AutomationProperties.SetName(connect, "Connect GitHub: opens GitHub in your browser to approve it");
            connect.Click += (_, _) => Faults.Run(() => model.ConnectAsync(null, CancellationToken.None));
        }

        var rows = new List<UIElement> { SettingsParts.Setting("Not connected", GitHubAccountWords.NotConnected(status), connect) };
        if (connect is not null)
        {
            group.Children.Add(SettingsParts.Frame(rows));
            group.Children.Add(new GitHubFold("Other ways to connect", "github.other", () => OtherWays(model, token)) { Margin = new Thickness(0, 4, 0, 0) });
            return;
        }

        // Neither AG1 Sharp's app nor the GitHub CLI: the two ways forward.
        rows.Add(SettingsParts.Setting("Install the GitHub CLI", "Free, from GitHub. Once it is installed, choose Check again and connect in your browser.", LinkButton(model, "Get the GitHub CLI", GitHubAccountWords.CliPage.AbsoluteUri, "github.cli.get", "Get the GitHub CLI from cli.github.com")));
        var paste = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Paste a token", IsEnabled = model.CanChange };
        AutomationProperties.SetAutomationId(paste, "github.token.show");
        AutomationProperties.SetName(paste, "Paste a token you made on GitHub");
        rows.Add(SettingsParts.Setting("Paste a token", "A fine-grained token you make on GitHub, limited to the repositories you choose.", paste));
        group.Children.Add(SettingsParts.Frame(rows));
        token.Visibility = Visibility.Collapsed;
        group.Children.Add(token);
        paste.Click += (_, _) => token.Visibility = token.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        var check = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Check again", Margin = new Thickness(0, 8, 0, 0) };
        AutomationProperties.SetAutomationId(check, "github.check");
        AutomationProperties.SetName(check, "Check again for the GitHub CLI");
        check.Click += (_, _) => Faults.Run(() => model.LoadAsync(CancellationToken.None));
        group.Children.Add(check);
    }

    /// <summary>"Other ways to connect": the GitHub CLI when AG1 Sharp's app is the primary way and the CLI is installed, then a pasted token.</summary>
    private static StackPanel OtherWays(GitHubConnectionViewModel model, FrameworkElement token)
    {
        Detach(token);
        var part = new StackPanel { Spacing = 8, Padding = new Thickness(0, 4, 0, 0) };
        if (GitHubAccountWords.CliInFold(model.Status))
        {
            var cli = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Connect with the GitHub CLI", IsEnabled = model.CanChange };
            AutomationProperties.SetAutomationId(cli, "github.connect.cli");
            AutomationProperties.SetName(cli, "Connect GitHub with the GitHub CLI installed on this PC");
            cli.Click += (_, _) => Faults.Run(() => model.ConnectAsync(GitHubWays.Cli, CancellationToken.None));
            part.Children.Add(SettingsParts.Frame([SettingsParts.Setting("The GitHub CLI", "Signs in through your browser with the GitHub CLI installed on this PC.", cli)]));
        }

        token.Visibility = Visibility.Visible;
        part.Children.Add(token);
        return part;
    }

    private static StackPanel Waiting(GitHubConnectionViewModel model, GitHubConnectBody flow)
    {
        var part = new StackPanel { Spacing = 8, Padding = new Thickness(16, 12, 16, 16) };
        part.Children.Add(new TextBlock { Text = "Waiting for you on GitHub", Style = SettingsParts.Style("Ag1SettingsName") });
        var line = new TextBlock { Text = GitHubAccountWords.Waiting(flow, model.CodeCopied), Style = SettingsParts.Style("Ag1SettingsLine"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(line, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        part.Children.Add(line);
        if (flow.Code is { } code)
        {
            var codeLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            var shown = new TextBlock { Text = code, Style = SettingsParts.Style("Ag1TextCode"), FontSize = 28, IsTextSelectionEnabled = true, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetAutomationId(shown, "github.code");
            AutomationProperties.SetName(shown, "One-time code: " + string.Join(' ', code.ToCharArray()) + (model.CodeCopied ? ", copied" : string.Empty));
            codeLine.Children.Add(shown);
            if (model.CodeCopied)
            {
                var copied = new TextBlock { Text = "Copied", Style = SettingsParts.Style("Ag1SettingsLine"), VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(copied, "github.code.copied");
                codeLine.Children.Add(copied);
            }
            else
            {
                var copy = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Copy", VerticalAlignment = VerticalAlignment.Center };
                AutomationProperties.SetAutomationId(copy, "github.code.copy");
                AutomationProperties.SetName(copy, "Copy the one-time code");
                copy.Click += (_, _) => model.CopyAgain();
                codeLine.Children.Add(copy);
            }

            part.Children.Add(codeLine);
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (GitHubAccountWords.GitHubPage(flow.Page) is not null)
        {
            actions.Children.Add(LinkButton(model, "Open GitHub again", flow.Page, "github.open", "Open GitHub's page again to enter the code"));
        }

        var cancel = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Cancel" };
        AutomationProperties.SetAutomationId(cancel, "github.connect.cancel");
        AutomationProperties.SetName(cancel, "Stop connecting GitHub");
        cancel.Click += (_, _) => Faults.Run(() => model.CancelAsync(CancellationToken.None));
        actions.Children.Add(cancel);
        part.Children.Add(actions);
        return part;
    }

    /// <summary>AG1 Sharp's app is authorised but installed on no account: one sentence, Check again, and the Host's install page.</summary>
    private static Grid NotInstalled(GitHubConnectionViewModel model, GitHubLinkBody? install)
    {
        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 10, 16, 12) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new TextBlock { Text = GitHubAccountWords.NotInstalledLine, Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(text, "github.install.none");
        AutomationProperties.SetLiveSetting(text, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        row.Children.Add(text);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        var check = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Check again" };
        AutomationProperties.SetAutomationId(check, "github.install.check");
        AutomationProperties.SetName(check, "Check again whether AG1 Sharp's GitHub app is installed");
        check.Click += (_, _) => Faults.Run(() => model.CheckAsync(CancellationToken.None));
        actions.Children.Add(check);
        if (install is not null)
        {
            Button open = LinkButton(model, "Install on GitHub", install.Page, "github.install", GitHubAccountWords.Clean(install.Words, "Install AG1 Sharp's GitHub app on your repositories"));
            open.Style = SettingsParts.Style("Ag1SettingsPrimary");
            actions.Children.Add(open);
        }

        Grid.SetColumn(actions, 1);
        row.Children.Add(actions);
        return row;
    }

    private static Grid Problem(GitHubConnectionViewModel model, string words)
    {
        Button? again = null;
        if (model.PrimaryWay is not null && model.CanChange)
        {
            again = new Button { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Connect again" };
            AutomationProperties.SetAutomationId(again, "github.connect.again");
            AutomationProperties.SetName(again, "Connect GitHub again");
            again.Click += (_, _) => Faults.Run(() => model.ConnectAsync(null, CancellationToken.None));
        }

        var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(16, 10, 16, 10) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Microsoft.UI.Xaml.Shapes.Path mark = SettingsParts.ProblemMark();
        mark.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(mark);
        var text = new TextBlock { Text = words, Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAutomationId(text, "github.problem");
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (again is not null)
        {
            Grid.SetColumn(again, 2);
            row.Children.Add(again);
        }

        return row;
    }

    private static IEnumerable<UIElement> Links(GitHubConnectionViewModel model, IReadOnlyList<GitHubLinkBody>? links) =>
        (links ?? []).Where(static link => GitHubAccountWords.GitHubPage(link.Page) is not null).Select((link, index) => (UIElement)SettingsParts.Row(
            GitHubAccountWords.Clean(link.Words, "Open on GitHub"),
            LinkButton(model, "Open on GitHub", link.Page, "github.link." + index.ToString(System.Globalization.CultureInfo.InvariantCulture), GitHubAccountWords.Clean(link.Words, "Open on GitHub"))));

    private static Button LinkButton(GitHubConnectionViewModel model, string words, string? page, string automationId, string name)
    {
        var button = new Button { Style = SettingsParts.Style("Ag1SettingsButton"), Content = words };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => _ = model.Open(page);
        return button;
    }

    private static void Detach(FrameworkElement element)
    {
        // Parent can lose the group once the group has left the page (GitHubAccessParts met it so); the visual parent still names it.
        if ((element.Parent ?? Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element)) is Panel panel)
        {
            _ = panel.Children.Remove(element);
        }
    }
}
