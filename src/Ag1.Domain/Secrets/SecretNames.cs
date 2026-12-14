namespace Ag1.Domain.Secrets;

/// <summary>
/// The shape of what the vault keeps (P6.4 contract 5; plan revision 90, C35): a kind and a name of lower-case letters,
/// digits, '.', '-' or '_', and a value of <see cref="Redactor.MinTold"/> characters to <see cref="MaxValueBytes"/>
/// bytes of UTF-8. A provider's key is kind <see cref="ProviderKind"/>, named by its profile's secret reference.
/// </summary>
public static class SecretNames
{
    /// <summary>The kind of a provider's key.</summary>
    public const string ProviderKind = "provider";

    /// <summary>The longest kind.</summary>
    public const int MaxKind = 64;

    /// <summary>The longest name.</summary>
    public const int MaxName = 128;

    /// <summary>The largest value, in bytes of UTF-8.</summary>
    public const int MaxValueBytes = 65_536;

    /// <summary>Why <paramref name="kind"/>/<paramref name="name"/> cannot name a secret, or null when it can.</summary>
    public static string? Refusal(string? kind, string? name) =>
        !IsName(kind, MaxKind) ? $"a secret's kind is 1 to {MaxKind} lower-case letters, digits, '.', '-' or '_'"
        : !IsName(name, MaxName) ? $"a secret's name is 1 to {MaxName} lower-case letters, digits, '.', '-' or '_'"
        : null;

    private static bool IsName(string? text, int max) =>
        text is { Length: > 0 } && text.Length <= max && text.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_');
}
