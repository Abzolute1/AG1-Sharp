using System.Text.Json;

namespace Ag1.Kernel.Verification;

/// <summary>The embedded profiles of contract 8 (<c>verifiers.json</c>; plan revision 40, C1), read once.</summary>
internal static class VerifierCatalog
{
    private const string Resource = "Ag1.Kernel.Verification.verifiers.json";

    private static readonly Lazy<IReadOnlyList<VerifierProfile>> Loaded = new(Load);

    public static IReadOnlyList<VerifierProfile> Profiles => Loaded.Value;

    private static IReadOnlyList<VerifierProfile> Load()
    {
        using Stream stream = typeof(VerifierCatalog).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The kernel is built without {Resource}.");
        using JsonDocument catalog = JsonDocument.Parse(stream);
        return [.. catalog.RootElement.GetProperty("profiles").EnumerateArray().Select(VerifierProfile.Read)];
    }
}
