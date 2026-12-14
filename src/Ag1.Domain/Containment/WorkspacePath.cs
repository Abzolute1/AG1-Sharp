using System.Diagnostics.CodeAnalysis;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Containment;

/// <summary>
/// A model-supplied path that passed the lexical rules of design spec §7.7 PA-2: a short list of plain
/// component names, relative to a workspace root. Passing these rules proves nothing about where the path leads;
/// that is decided component by component when it is opened. The rules only refuse; they never allow.
/// </summary>
public sealed class WorkspacePath
{
    /// <summary>The longest path, in UTF-16 units.</summary>
    public const int MaxLength = 32_000;

    /// <summary>The most components a path may have.</summary>
    public const int MaxComponents = 64;

    /// <summary>The longest component, in UTF-16 units.</summary>
    public const int MaxComponentLength = 255;

    private const string ForbiddenCharacters = "*?\"<>|";
    private const string DeviceDigits = "0123456789¹²³";

    private static readonly string[] ReservedStems = ["CON", "PRN", "AUX", "NUL"];
    private static readonly string[] NumberedDevices = ["COM", "LPT"];

    private WorkspacePath(string[] components) => Components = components;

    /// <summary>The component names, outermost first. Never empty.</summary>
    public IReadOnlyList<string> Components { get; }

    /// <summary>Parses <paramref name="text"/>.</summary>
    /// <exception cref="WorkspacePathException">The path breaks a lexical rule; <see cref="WorkspacePathException.Refusal"/> says which.</exception>
    public static WorkspacePath Parse(string? text) =>
        TryParse(text, out WorkspacePath? path, out PathRefusal refusal)
            ? path
            : throw new WorkspacePathException(refusal, $"The path is refused: {refusal}.");

    /// <summary>Parses <paramref name="text"/> without throwing.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out WorkspacePath? path, out PathRefusal refusal)
    {
        path = null;
        refusal = CheckWhole(text);
        if (refusal != PathRefusal.None)
        {
            return false;
        }

        string[] components = text!.Split(['\\', '/']);
        if (components.Length > MaxComponents)
        {
            refusal = PathRefusal.TooDeep;
            return false;
        }

        foreach (string component in components)
        {
            refusal = CheckComponent(component);
            if (refusal != PathRefusal.None)
            {
                return false;
            }
        }

        path = new WorkspacePath(components);
        return true;
    }

    /// <summary>The components joined by backslashes, for messages.</summary>
    public override string ToString() => string.Join('\\', Components);

    private static PathRefusal CheckWhole(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return PathRefusal.Empty;
        }

        if (text.Length > MaxLength)
        {
            return PathRefusal.TooLong;
        }

        if (IsSeparator(text[0]))
        {
            return text.Length > 1 && IsSeparator(text[1]) ? PathRefusal.UncOrDevice : PathRefusal.Rooted;
        }

        return text.Length > 1 && text[1] == ':' && char.IsAsciiLetter(text[0]) ? PathRefusal.Rooted : PathRefusal.None;
    }

    private static PathRefusal CheckComponent(string component)
    {
        if (component.Length == 0)
        {
            return PathRefusal.EmptyComponent;
        }

        if (component is "." or "..")
        {
            return PathRefusal.DotComponent;
        }

        foreach (char c in component)
        {
            if (c < ' ')
            {
                return PathRefusal.ControlCharacter;
            }

            if (c == ':')
            {
                return PathRefusal.AlternateDataStream;
            }

            if (ForbiddenCharacters.Contains(c, StringComparison.Ordinal))
            {
                return PathRefusal.ForbiddenCharacter;
            }
        }

        if (component[^1] is ' ' or '.')
        {
            return PathRefusal.TrailingDotOrSpace;
        }

        if (component.Length > MaxComponentLength)
        {
            return PathRefusal.ComponentTooLong;
        }

        return IsReservedDeviceName(component) ? PathRefusal.DeviceName : PathRefusal.None;
    }

    /// <summary>Whether the part before the first dot names a legacy device: CON, PRN, AUX, NUL, COM0-9, LPT0-9.</summary>
    private static bool IsReservedDeviceName(string component)
    {
        int dot = component.IndexOf('.', StringComparison.Ordinal);
        ReadOnlySpan<char> stem = (dot < 0 ? component : component[..dot]).AsSpan().TrimEnd(' ');
        foreach (string reserved in ReservedStems)
        {
            if (stem.Equals(reserved, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (stem.Length != 4 || !DeviceDigits.Contains(stem[3], StringComparison.Ordinal))
        {
            return false;
        }

        foreach (string device in NumberedDevices)
        {
            if (stem[..3].Equals(device, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSeparator(char c) => c is '\\' or '/';
}
