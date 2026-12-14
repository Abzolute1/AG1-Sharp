namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// One version of a mockup the owner's message is about (2026-12-10): shown above the message box, and sent as the message's first words,
/// <c>About mockup NAME (version N):</c>.
/// </summary>
/// <param name="Name">The mockup's name.</param>
/// <param name="Version">The version the owner was looking at.</param>
/// <param name="Title">Its title, which the model wrote; for the row above the message box.</param>
public sealed record MockupReference(string Name, int Version, string Title)
{
    /// <summary>The first words of a message about it.</summary>
    public string Lead => MockupWords.About(Name, Version);
}
