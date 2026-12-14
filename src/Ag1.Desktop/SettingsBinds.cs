namespace Ag1.Desktop;

/// <summary>The small functions Settings' markup binds through (v11, stage D): ids and names made from an item, and a coming row's fade.</summary>
internal static class SettingsBinds
{
    /// <summary>A coming provider's row is drawn quieter; every other at full strength.</summary>
    public static double Faded(bool coming) => coming ? 0.6 : 1;

    /// <summary>A control's automation id under its row's: <c>models.provider.anthropic.add</c>.</summary>
    public static string Id(string stem, string part) => stem + "." + part;

    /// <summary>A key control's automation id, as the API keys page named them: <c>secrets.provider.anthropic.value</c>.</summary>
    public static string KeyId(string provider, string part) => "secrets.provider." + provider + "." + part;

    /// <summary>A connected provider's tile is the foreground's, its letter dark; any other's the muted surface.</summary>
    public static Microsoft.UI.Xaml.Media.Brush TileBrush(bool connected) => Brush(connected ? "Ag1ForegroundBrush" : "Ag1MutedBrush");

    /// <summary>The letter on a provider's tile.</summary>
    public static Microsoft.UI.Xaml.Media.Brush TileText(bool connected) => Brush(connected ? "Ag1OnPrimaryBrush" : "Ag1ForegroundBrush");

    /// <summary>The letter shows where no mark is supplied.</summary>
    public static Microsoft.UI.Xaml.Visibility NoMark(string? mark) => string.IsNullOrEmpty(mark) ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>The mark shows where one is supplied.</summary>
    public static Microsoft.UI.Xaml.Visibility HasMark(string? mark) => string.IsNullOrEmpty(mark) ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    /// <summary>A provider's mark, from the address supplied; none when there is none.</summary>
    public static Microsoft.UI.Xaml.Media.ImageSource? MarkOf(string? mark) => mark switch
    {
        null or "" => null,
        _ when Uri.TryCreate(mark, UriKind.Absolute, out Uri? address) => new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(address),
        _ => new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/Providers/" + mark)) { DecodePixelWidth = 48, DecodePixelType = Microsoft.UI.Xaml.Media.Imaging.DecodePixelType.Logical },
    };

    /// <summary>A framed list's row opened in place sits on the disabled control's fill; a closed one on the page.</summary>
    public static Microsoft.UI.Xaml.Media.Brush OpenFill(bool open) => Brush(open ? "Ag1ControlDisabledBrush" : "Ag1TransparentBrush");

    /// <summary>A connected provider's line: the row line's quiet colour while its key is accepted, the primary colour when it was refused.</summary>
    public static Microsoft.UI.Xaml.Media.Brush LineInk(bool fine) => Brush(fine ? "Ag1SubtleForegroundBrush" : "Ag1ForegroundBrush");

    /// <summary>The outline problem mark shows only beside a refused key.</summary>
    public static Microsoft.UI.Xaml.Visibility ProblemMark(bool fine) => fine ? Microsoft.UI.Xaml.Visibility.Collapsed : Microsoft.UI.Xaml.Visibility.Visible;

    /// <summary>The quiet line of a connected provider: its state, then its models.</summary>
    public static string ConnectedLine(bool accepted, string models) => (accepted ? "Connected" : "Key not accepted") + (models.Length > 0 ? " · " + models : string.Empty);

    /// <summary>The help under a key's field (Settings-v11): how it is checked before it is kept.</summary>
    public static string KeyHelp(string name) => "Checked with " + name + " before it is saved. Checking costs nothing.";

    /// <summary>A row's quiet state word shows unless it only repeats the section it stands in ("Connected").</summary>
    public static Microsoft.UI.Xaml.Visibility Quiet(string state, bool connected) =>
        state.Length > 0 && !(connected && string.Equals(state, "Connected", StringComparison.Ordinal)) ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    /// <summary>"Connected" for a token the Host keeps; nothing otherwise, where "Add token" stands.</summary>
    public static string Kept(bool present) => present ? "Connected" : string.Empty;

    /// <summary>Makes each choice of <paramref name="choices"/> as wide as the column, so its check stands at the column's right edge.</summary>
    public static void Fill(Microsoft.UI.Xaml.Controls.RadioButtons choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        choices.SizeChanged += (_, args) =>
        {
            foreach (Microsoft.UI.Xaml.Controls.RadioButton choice in choices.Items.OfType<Microsoft.UI.Xaml.Controls.RadioButton>())
            {
                choice.Width = args.NewSize.Width;
            }
        };
    }

    private static Microsoft.UI.Xaml.Media.Brush Brush(string key) => (Microsoft.UI.Xaml.Media.Brush)Microsoft.UI.Xaml.Application.Current.Resources[key];

    /// <summary>A control's name: <paramref name="words"/> then <paramref name="name"/>.</summary>
    public static string Words(string words, string name) => words + " " + name;
}
