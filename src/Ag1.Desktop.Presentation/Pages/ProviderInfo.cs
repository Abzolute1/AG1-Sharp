namespace Ag1.Desktop.Presentation.Pages;

/// <summary>One provider as the Host states it (v11, stage D; <c>provider.list</c>'s shape, by owner decision).</summary>
/// <param name="Id">Its id, which <c>provider.setKey</c> names.</param>
/// <param name="Name">Its name, for example <c>Anthropic</c>.</param>
/// <param name="Support">Ready, limited, or planned: a planned one shows as coming, never as broken.</param>
/// <param name="Connected">Whether a key is kept for it.</param>
/// <param name="Models">The names of the models it gives, in the Host's order.</param>
/// <param name="Tested">Whether its adapter was tested against the provider.</param>
/// <param name="Checked">When its key was last checked; null when never.</param>
/// <param name="Problem">What the provider said when the key was last checked and refused, in its own words; null when nothing.</param>
public sealed record ProviderInfo(string Id, string Name, ProviderSupport Support, bool Connected, IReadOnlyList<string> Models, bool Tested = false, DateTimeOffset? Checked = null, string? Problem = null)
{
    /// <summary>Whether it is a model server found on this PC: the section's "On this PC", not a provider row.</summary>
    public bool Local { get; init; }

    /// <summary>Whether it is set up with an address of the owner's, which this page does not take yet: the CLI's <c>ag1s provider add</c> does.</summary>
    public bool NeedsAddress { get; init; }

    public Uri? ServerUrl { get; init; }

    /// <summary>What its support means, in a sentence; null for ready.</summary>
    public string? SupportNote { get; init; }
}
