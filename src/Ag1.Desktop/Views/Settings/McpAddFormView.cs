using System.Collections.Specialized;
using System.ComponentModel;
using Ag1.Desktop.Presentation.Pages;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Ag1.Desktop.Views.Settings;

/// <summary>
/// "Add a server", opened in place above the list in one thin frame on the raised fill: a choice of a program on this PC or an address,
/// the name, then the program with Browse, its arguments and whether it may change files, or the address; the secrets (environment
/// variables or headers) each as a name and a password box; Add server, Test (before it is added, nothing kept) and Cancel. A secret's box is read once when Add server is pressed
/// and emptied at once, before the Host answers; it is never bound, named or copied. The controls are made once, so typing is never lost.
/// </summary>
internal sealed class McpAddFormView : UserControl
{
    private readonly McpServersViewModel _page;
    private readonly McpAddForm _form;
    private readonly RadioButton _program = new() { Content = "A program on this PC", Style = SettingsParts.Style("Ag1ChoiceRadio") };
    private readonly RadioButton _address = new() { Content = "An address", Style = SettingsParts.Style("Ag1ChoiceRadio") };
    private readonly TextBox _name = Field("notes", "mcp.add.name", "The server's name");
    private readonly TextBox _path = Field(@"C:\tools\notes-server.exe", "mcp.add.program", "The program's full path");
    private readonly Button _browse = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Browse…" };
    private readonly TextBox _arguments = Field("--vault \"C:\\Notes\"", "mcp.add.arguments", "The program's arguments");
    private readonly ToggleSwitch _changes = new() { Style = SettingsParts.Style("Ag1Switch"), OnContent = string.Empty, OffContent = string.Empty };
    private readonly TextBox _url = Field("https://mcp.example.com/mcp", "mcp.add.address", "The server's address");
    private readonly StackPanel _programPart = new() { Spacing = 16 };
    private readonly StackPanel _addressPart = new() { Spacing = 16 };
    private readonly TextBlock _secretsLabel = new() { Style = SettingsParts.Style("Ag1SettingsLabel") };
    private readonly TextBlock _secretsHelp = new() { Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel _secrets = new() { Spacing = 8 };
    private readonly Button _addSecret = new() { Style = SettingsParts.Style("Ag1SettingsQuiet") };
    private readonly TextBlock _problem = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap };
    private readonly Button _add = new() { Style = SettingsParts.Style("Ag1SettingsPrimary"), Content = "Add server" };
    private readonly Button _cancel = new() { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Cancel" };
    private readonly ComboBox _folder = new() { Style = SettingsParts.Style("Ag1SettingsComboBox"), PlaceholderText = "Choose a folder for testing", DisplayMemberPath = "RootPath", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _test = new() { Style = SettingsParts.Style("Ag1SettingsButton"), Content = "Test" };
    private readonly TextBlock _testWords = new() { Style = SettingsParts.Style("Ag1TextInterface"), TextWrapping = TextWrapping.Wrap };
    private readonly Dictionary<McpSecretField, (Grid Row, TextBox Name, PasswordBox Value)> _boxes = [];
    private readonly Func<Task<string?>> _pick;

    public McpAddFormView(McpServersViewModel page, Func<Task<string?>> pick)
    {
        ArgumentNullException.ThrowIfNull(page);
        (_page, _form, _pick) = (page, page.Form, pick);
        var body = new StackPanel { Spacing = 16, Padding = new Thickness(16, 16, 16, 16) };
        body.Children.Add(Choice());
        body.Children.Add(Labelled("Name", _name, "How the agent names its tools: lower-case letters, digits, - or _."));

        var pathLine = new Grid { ColumnSpacing = 8 };
        pathLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        pathLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pathLine.Children.Add(_path);
        Grid.SetColumn(_browse, 1);
        pathLine.Children.Add(_browse);
        _programPart.Children.Add(Labelled("Program", pathLine, "It runs contained, in the folder of the session that uses it, with no internet."));
        _programPart.Children.Add(Labelled("Arguments", _arguments, "As on a command line. Put a value with spaces in double quotes."));
        var changes = new Grid { ColumnSpacing = 16 };
        changes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        changes.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var changeWords = new StackPanel();
        changeWords.Children.Add(new TextBlock { Text = "Let it change files", Style = SettingsParts.Style("Ag1SettingsLabel"), Margin = new Thickness(0) });
        changeWords.Children.Add(new TextBlock { Text = "Off: it only reads the folder it works in. On: it may also change files there.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        changes.Children.Add(changeWords);
        Grid.SetColumn(_changes, 1);
        changes.Children.Add(_changes);
        AutomationProperties.SetAutomationId(_changes, "mcp.add.changes");
        AutomationProperties.SetName(_changes, "Let it change files in the folder it works in");
        _programPart.Children.Add(Limited(changes));
        _addressPart.Children.Add(Labelled("Address", _url, "Reached only through AG1 Sharp's own connection, and only this address."));
        body.Children.Add(_programPart);
        body.Children.Add(_addressPart);

        var secrets = new StackPanel();
        secrets.Children.Add(_secretsLabel);
        secrets.Children.Add(_secretsHelp);
        secrets.Children.Add(Limited(_secrets));
        _addSecret.Margin = new Thickness(-SettingsParts.QuietInset, 4, 0, 0);
        secrets.Children.Add(_addSecret);
        body.Children.Add(secrets);
        AutomationProperties.SetAutomationId(_addSecret, "mcp.add.secret");

        body.Children.Add(new TextBlock { Text = "AG1 Sharp shows you exactly what will run and asks you before it adds it, and before it keeps each secret. Once added, it is tested.", Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0) });
        AutomationProperties.SetAutomationId(_problem, "mcp.add.problem");
        AutomationProperties.SetLiveSetting(_problem, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Assertive);
        body.Children.Add(_problem);
        body.Children.Add(_folder);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(_add);
        buttons.Children.Add(_test);
        buttons.Children.Add(_cancel);
        body.Children.Add(buttons);
        AutomationProperties.SetAutomationId(_test, "mcp.add.test");
        AutomationProperties.SetName(_test, "Test it before adding it: nothing is kept");
        AutomationProperties.SetAutomationId(_testWords, "mcp.add.test.result");
        AutomationProperties.SetLiveSetting(_testWords, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        body.Children.Add(_testWords);
        AutomationProperties.SetAutomationId(_add, "mcp.add.save");
        AutomationProperties.SetName(_add, "Add the server; AG1 Sharp asks you first");
        AutomationProperties.SetAutomationId(_cancel, "mcp.add.cancel");

        var frame = SettingsParts.Frame([body]);
        frame.Background = SettingsParts.Brush("Ag1ControlDisabledBrush");
        frame.Margin = new Thickness(0, 12, 0, 0);
        Content = frame;
        Wire();
        Show();
    }

    /// <summary>Empties every secret's box: the topic was left, or the form closed.</summary>
    public void Forget()
    {
        foreach ((_, _, PasswordBox value) in _boxes.Values)
        {
            value.Password = string.Empty;
        }
    }

    private static TextBox Field(string placeholder, string id, string name)
    {
        var box = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), PlaceholderText = placeholder, MinWidth = 0 };
        AutomationProperties.SetAutomationId(box, id);
        AutomationProperties.SetName(box, name);
        return box;
    }

    /// <summary>Lets <paramref name="content"/> stretch up to 560 px, from the left.</summary>
    private static Grid Limited(FrameworkElement content)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1000, GridUnitType.Star), MaxWidth = 560 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(content);
        return grid;
    }

    private static StackPanel Labelled(string label, FrameworkElement field, string help)
    {
        var part = new StackPanel();
        part.Children.Add(new TextBlock { Text = label, Style = SettingsParts.Style("Ag1SettingsLabel") });
        part.Children.Add(Limited(field));
        part.Children.Add(new TextBlock { Text = help, Style = SettingsParts.Style("Ag1SettingsHelp"), TextWrapping = TextWrapping.Wrap });
        return part;
    }

    private ContentControl Choice()
    {
        var choices = new RadioButtons { MaxColumns = 2 };
        choices.Items.Add(_program);
        choices.Items.Add(_address);
        AutomationProperties.SetAutomationId(_program, "mcp.add.kind.program");
        AutomationProperties.SetAutomationId(_address, "mcp.add.kind.address");
        AutomationProperties.SetName(choices, "What the server is");
        SettingsParts.Even(choices);
        return new ContentControl { Content = new Border { Style = SettingsParts.Style("Ag1SegmentFrame"), Child = choices }, IsTabStop = false, HorizontalAlignment = HorizontalAlignment.Left };
    }

    private void ChangeKind(bool program)
    {
        if (_form.IsProgram != program)
        {
            // Empty password controls synchronously, before the next layout can relabel them.
            Forget();
            _form.IsProgram = program;
        }
    }

    private void Wire()
    {
        Loaded += (_, _) =>
        {
            if (_form.IsOpen)
            {
                _ = _name.Focus(FocusState.Programmatic);
            }
        };
        _program.Checked += (_, _) => ChangeKind(program: true);
        _address.Checked += (_, _) => ChangeKind(program: false);
        _name.TextChanged += (_, _) => _form.Name = _name.Text;
        _path.TextChanged += (_, _) => _form.Program = _path.Text;
        _arguments.TextChanged += (_, _) => _form.Arguments = _arguments.Text;
        _url.TextChanged += (_, _) => _form.Address = _url.Text;
        _changes.Toggled += (_, _) => _form.MayChangeFiles = _changes.IsOn;
        _browse.Click += (_, _) => Faults.Run(BrowseAsync);
        _addSecret.Click += (_, _) => _form.AddSecret();
        _add.Click += (_, _) => Send();

        // Tested as it stands before it is added: nothing is kept, and no secret is read, since a server with a key is tested once added.
        _test.Click += (_, _) => Faults.Run(() => _page.TestFormAsync([.. _form.Secrets.Select(static _ => string.Empty)], CancellationToken.None));
        _cancel.Click += (_, _) =>
        {
            Forget();
            _page.ToggleForm();
        };
        AutomationProperties.SetAutomationId(_folder, "mcp.add.folder");
        AutomationProperties.SetName(_folder, "Folder for testing this program");
        _folder.SelectionChanged += (_, _) =>
        {
            if (_folder.SelectedItem is Ag1.Contracts.Ipc.WorkspaceInfoBody folder)
            {
                _form.TestFolder = folder.WorkspaceId;
            }
        };
        _page.PropertyChanged += OnFormChanged;
        _form.PropertyChanged += OnFormChanged;
        _form.Secrets.CollectionChanged += OnSecretsChanged;
        Unloaded += (_, _) =>
        {
            Forget();
            _page.PropertyChanged -= OnFormChanged;
            _form.PropertyChanged -= OnFormChanged;
            _form.Secrets.CollectionChanged -= OnSecretsChanged;
        };
    }

    private void OnFormChanged(object? sender, PropertyChangedEventArgs args) => DispatcherQueue.TryEnqueue(Show);

    private void OnSecretsChanged(object? sender, NotifyCollectionChangedEventArgs args) => DispatcherQueue.TryEnqueue(() =>
    {
        foreach (McpSecretField gone in _boxes.Keys.Where(field => !_form.Secrets.Contains(field)).ToList())
        {
            _boxes[gone].Value.Password = string.Empty;
            _ = _secrets.Children.Remove(_boxes[gone].Row);
            _ = _boxes.Remove(gone);
        }

        foreach (McpSecretField field in _form.Secrets.Where(field => !_boxes.ContainsKey(field)))
        {
            Grid row = SecretRow(field, out TextBox name, out PasswordBox value);
            _boxes[field] = (row, name, value);
            _secrets.Children.Add(row);
            _ = name.Focus(FocusState.Programmatic);
        }

        Show();
    });

    private Grid SecretRow(McpSecretField field, out TextBox name, out PasswordBox value)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        name = new TextBox { Style = SettingsParts.Style("Ag1SettingsTextBox"), PlaceholderText = _form.IsProgram ? "API_TOKEN" : "Authorization", MinWidth = 0, Text = field.Name };
        TextBox named = name;
        name.TextChanged += (_, _) => field.Name = named.Text;
        AutomationProperties.SetAutomationId(name, "mcp.add.secret." + field.Number + ".name");
        AutomationProperties.SetName(name, _form.SecretLabel + " name");
        value = new PasswordBox { Style = SettingsParts.Style("Ag1SettingsField"), PlaceholderText = _form.IsProgram ? "Its value, kept secret" : "Its whole value, kept secret", MinWidth = 0 };
        AutomationProperties.SetAutomationId(value, "mcp.add.secret." + field.Number + ".value");
        AutomationProperties.SetName(value, _form.SecretLabel + " value: sent to the vault once, never shown again");
        var remove = new Button { Style = SettingsParts.Style("Ag1SettingsQuiet"), Content = "Remove" };
        AutomationProperties.SetAutomationId(remove, "mcp.add.secret." + field.Number + ".remove");
        AutomationProperties.SetName(remove, _form.IsProgram ? "Remove this variable" : "Remove this header");
        remove.Click += (_, _) => _form.Secrets.Remove(field);
        Grid.SetColumn(value, 1);
        Grid.SetColumn(remove, 2);
        row.Children.Add(name);
        row.Children.Add(value);
        row.Children.Add(remove);
        return row;
    }

    private void Show()
    {
        McpAddForm form = _form;
        _program.IsChecked = form.IsProgram;
        _address.IsChecked = !form.IsProgram;
        Same(_name, form.Name);
        Same(_path, form.Program);
        Same(_arguments, form.Arguments);
        Same(_url, form.Address);
        _changes.IsOn = form.MayChangeFiles;
        _programPart.Visibility = form.IsProgram ? Visibility.Visible : Visibility.Collapsed;
        _addressPart.Visibility = form.IsProgram ? Visibility.Collapsed : Visibility.Visible;
        _secretsLabel.Text = form.IsProgram ? "Environment variables" : "Headers";
        _secretsHelp.Text = form.IsProgram
            ? "For a key or token the program reads from its environment. Each value goes to Windows' credential vault and is never shown again."
            : "For a key or token the address asks for, such as Authorization with Bearer and your token as its value. Each value goes to Windows' credential vault and is never shown again.";
        _addSecret.Content = form.AddSecretWords;
        if (_boxes.Count > 0)
        {
            _secretsHelp.Text += " Switching between a program and an address clears these fields.";
        }

        foreach ((_, TextBox name, PasswordBox value) in _boxes.Values)
        {
            name.PlaceholderText = form.IsProgram ? "API_TOKEN" : "Authorization";
            value.PlaceholderText = form.IsProgram ? "Its value, kept secret" : "Its whole value, kept secret";
        }
        _problem.Text = form.Problem;
        _problem.Visibility = form.HasProblem ? Visibility.Visible : Visibility.Collapsed;
        bool can = _page.CanChange && !form.IsBusy;
        _folder.Visibility = form.IsProgram ? Visibility.Visible : Visibility.Collapsed;
        _folder.ItemsSource = _page.Folders;
        _folder.SelectedItem = _page.Folders.FirstOrDefault(folder => folder.WorkspaceId == form.TestFolder);
        _folder.IsEnabled = can && !form.IsTesting;
        IsEnabled = !form.IsBusy;
        _cancel.IsEnabled = !form.IsTesting;
        _add.IsEnabled = can && !form.IsTesting;
        _add.Content = form.IsBusy ? "Adding…" : "Add server";
        _test.IsEnabled = can && !form.IsTesting;
        _testWords.Text = form.TestWords;
        _testWords.Visibility = form.TestWords.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _browse.IsEnabled = _addSecret.IsEnabled = can;
    }

    /// <summary>Gives <paramref name="box"/> <paramref name="text"/> unless it holds it already, so typing keeps its caret.</summary>
    private static void Same(TextBox box, string text)
    {
        if (!string.Equals(box.Text, text, StringComparison.Ordinal))
        {
            box.Text = text;
        }
    }

    private async Task BrowseAsync()
    {
        if (await _pick().ConfigureAwait(true) is { } path)
        {
            _form.Program = path;
            if (_form.Name.Length == 0)
            {
                string suggested = new([.. Path.GetFileNameWithoutExtension(path).Select(char.ToLowerInvariant).Select(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '-' or '_' ? c : '-')]);
                _form.Name = suggested.Length > 0 && char.IsAsciiLetterLower(suggested[0]) ? suggested[..Math.Min(32, suggested.Length)] : string.Empty;
            }
        }
    }

    /// <summary>Reads every secret's box once, empties them at once, and sends the form.</summary>
    private void Send()
    {
        if (_form.IsBusy || _form.IsTesting)
        {
            return;
        }

        string[] values = [.. _form.Secrets.Select(field => _boxes.TryGetValue(field, out (Grid Row, TextBox Name, PasswordBox Value) boxes) ? boxes.Value.Password : string.Empty)];
        Forget();
        Faults.Run(() => _page.AddAsync(values, CancellationToken.None));
    }
}
