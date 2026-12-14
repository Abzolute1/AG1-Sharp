using System.Globalization;
using Ag1.Domain.Errors;

namespace Ag1.Host.LocalModels.Settings;

/// <summary>
/// Checks a value the owner gives a setting and writes it one way: whole numbers without separators (a context length may be written
/// <c>32K</c>), fractions with a point, choices and switches in lower case. Extra arguments may not carry a flag the harness sets
/// itself or one a setting above stands for. A refusal says what is accepted, in words.
/// </summary>
internal static class SettingValues
{
    /// <summary><paramref name="raw"/> as the setting <paramref name="definition"/> keeps it.</summary>
    /// <exception cref="Ag1Exception">With <see cref="ErrorCodes.LocalSettingInvalid"/>: the value is not one the setting takes.</exception>
    public static string Normalize(SettingDefinition definition, string raw)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(raw);
        string value = raw.Trim();
        return definition.Kind switch
        {
            "number" => Number(definition, value),
            "fraction" => Fraction(definition, value),
            "choice" or "switch" => Choice(definition, value),
            _ => Extra(value),
        };
    }

    private static string Number(SettingDefinition definition, string value)
    {
        if (string.Equals(definition.Key, SettingCatalog.GpuLayers, StringComparison.Ordinal) && string.Equals(value, SettingCatalog.All, StringComparison.OrdinalIgnoreCase))
        {
            return SettingCatalog.All;
        }

        long factor = string.Equals(definition.Key, SettingCatalog.Context, StringComparison.Ordinal) && (value.EndsWith('k') || value.EndsWith('K')) ? 1_024 : 1;
        string digits = factor > 1 ? value[..^1] : value;
        if (!long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long number) || number * factor < definition.Minimum || number * factor > definition.Maximum)
        {
            string all = string.Equals(definition.Key, SettingCatalog.GpuLayers, StringComparison.Ordinal) ? ", or all" : string.Empty;
            throw Refused($"{definition.Label} is a whole number from {definition.Minimum.ToString("N0", CultureInfo.InvariantCulture)} to {definition.Maximum.ToString("N0", CultureInfo.InvariantCulture)}{all}; '{value}' is not.");
        }

        return (number * factor).ToString(CultureInfo.InvariantCulture);
    }

    private static string Fraction(SettingDefinition definition, string value)
    {
        if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number) || number < definition.Minimum || number > definition.Maximum)
        {
            throw Refused($"{definition.Label} is a number from {definition.Minimum.ToString(CultureInfo.InvariantCulture)} to {definition.Maximum.ToString(CultureInfo.InvariantCulture)}, written with a point, such as 0.7; '{value}' is not.");
        }

        return number.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string Choice(SettingDefinition definition, string value)
    {
        string? chosen = definition.Choices!.FirstOrDefault(choice => string.Equals(choice, value, StringComparison.OrdinalIgnoreCase));
        return chosen ?? throw Refused($"{definition.Label} is one of {string.Join(", ", definition.Choices!)}; '{value}' is not.");
    }

    /// <summary>Extra arguments, read as a command line; a flag the harness or a setting above stands for is refused.</summary>
    private static string Extra(string value)
    {
        foreach (string argument in WindowsCommandLine.Split(value).Where(static argument => argument.StartsWith('-')))
        {
            string flag = argument.Split('=', 2)[0];
            if (SettingCatalog.HarnessFlags.Contains(flag, StringComparer.Ordinal))
            {
                throw Refused($"'{flag}' is set by AG1 Sharp itself, so that the server serves this model on this PC only; leave it out.");
            }

            if (SettingCatalog.Every.FirstOrDefault(definition => definition.Flags.Contains(flag, StringComparer.Ordinal)) is { } setting)
            {
                throw Refused($"'{flag}' is the setting {setting.Label}; set it there instead.");
            }
        }

        return value;
    }

    private static Ag1Exception Refused(string message) => new(ErrorCodes.LocalSettingInvalid, message);
}
