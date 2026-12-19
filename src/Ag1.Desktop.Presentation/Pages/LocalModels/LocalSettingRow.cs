using System.Globalization;
using Ag1.Contracts.Ipc;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// One setting of a local model, opened in place (LocalModels-v11): its label, its value in a field, a choice or a switch, and under
/// it the Host's one plain line of what it does with the suggestion for this PC. Changing it saves at once; what shows after is the
/// Host's answer.
/// </summary>
public sealed partial class LocalSettingRow : ObservableObject
{
    public LocalSettingRow(SettingBody body, long? trainedContext)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
        TrainedContext = trainedContext;
        Text = Shown(body);
    }

    /// <summary>What the Host said of it.</summary>
    public SettingBody Body { get; private set; }

    /// <summary>The context the model was trained for, said under the context length.</summary>
    public long? TrainedContext { get; }

    /// <summary>What its field holds now: the value typed, or the Host's.</summary>
    [ObservableProperty]
    public partial string Text { get; set; }

    /// <summary>Its key.</summary>
    public string Key => Body.Key;

    /// <summary>Its label.</summary>
    public string Label => Body.Label;

    /// <summary>Whether it is a field of digits or words, rather than a choice or a switch.</summary>
    public bool IsField => Body.Kind is "number" or "fraction" or "text";

    /// <summary>Whether it is a choice of words.</summary>
    public bool IsChoice => string.Equals(Body.Kind, "choice", StringComparison.Ordinal);

    /// <summary>Whether it is a switch.</summary>
    public bool IsSwitch => string.Equals(Body.Kind, "switch", StringComparison.Ordinal);

    /// <summary>Whether a page shows it under Advanced.</summary>
    public bool Advanced => Body.Advanced;

    /// <summary>The words a choice takes.</summary>
    public IReadOnlyList<string> Choices => Body.Choices ?? [];

    /// <summary>Whether the switch is on.</summary>
    public bool IsOn => string.Equals(Body.Effective, "on", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the owner chose a value of their own rather than the suggestion.</summary>
    public bool IsChanged => Body.Value is not null;

    /// <summary>The automation id of its control.</summary>
    public string AutomationId => "localmodels.setting." + Body.Key;

    /// <summary>
    /// The line under it: the Host's explanation, the trained context for the context length, and the suggestion when the value differs
    /// from it or follows it.
    /// </summary>
    public string Help
    {
        get
        {
            string help = Body.Explanation;
            if (string.Equals(Body.Key, "contextLength", StringComparison.Ordinal) && TrainedContext is { } trained)
            {
                help += " Trained for " + Measures.Count(trained) + ".";
            }

            if (Body.Suggested is { } suggested && suggested.Length > 0)
            {
                help += IsChanged && !string.Equals(Body.Value, suggested, StringComparison.Ordinal)
                    ? " Suggested for this PC: " + Readable(suggested) + "."
                    : " Suggested for this PC.";
            }

            return help;
        }
    }

    /// <summary>Takes the Host's answer for it.</summary>
    public void Take(SettingBody body) => Take(body, keepDraft: false);

    internal void Take(SettingBody body, bool keepDraft)
    {
        ArgumentNullException.ThrowIfNull(body);
        Body = body;
        if (!keepDraft)
        {
            Text = Shown(body);
        }

        OnPropertyChanged(string.Empty);
    }

    /// <summary>Whether <see cref="Text"/> differs from what the Host holds, so leaving the field saves it.</summary>
    public bool Edited => !string.Equals(ValueToSave, Normalize(Shown(Body)), StringComparison.Ordinal);

    internal string ValueToSave => Normalize(Text);

    private string Normalize(string text)
    {
        string value = text.Trim();
        if (Body.Kind is "fraction" && value.Count(static c => c == ',') == 1 && !value.Contains('.', StringComparison.Ordinal))
        {
            return value.Replace(',', '.');
        }

        return Body.Kind is "number" ? Normal(value) : value;
    }

    private static string Shown(SettingBody body)
    {
        string value = body.Value ?? body.Effective ?? string.Empty;
        return body.Kind is "number" ? Readable(value) : value;
    }

    /// <summary>A whole number with its thousands grouped ("90,000"); anything else as it is.</summary>
    private static string Readable(string value) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long number) && number >= 10_000 ? Measures.Count(number) : value;

    /// <summary>What is sent: the digits without their grouping, trimmed.</summary>
    public static string Normal(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string trimmed = text.Trim();
        string[] groups = trimmed.Split(',', ' ');
        return groups.Length > 1 && groups[0].Length is >= 1 and <= 3
            && groups.Skip(1).All(static group => group.Length == 3)
            && groups.All(static group => group.All(char.IsAsciiDigit))
            ? string.Concat(groups)
            : trimmed;
    }
}
