using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One secret of a server being added: an environment variable of a program, or a header of an address. Only its name is held here;
/// its value is typed in a password box, read once when the server is added, sent to the vault, and never kept or shown again.
/// </summary>
/// <param name="number">Its place among the form's secrets, for its controls' automation ids.</param>
public sealed partial class McpSecretField(int number) : ObservableObject
{
    /// <summary>Its place among the form's secrets.</summary>
    public int Number { get; } = number;

    /// <summary>The variable's or the header's name.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;
}
