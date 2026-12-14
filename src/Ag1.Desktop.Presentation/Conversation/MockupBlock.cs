using System.Globalization;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A mockup the model showed (the owner's request of 2026-12-10), as a compact card after the step that showed it: its title, its name,
/// the version stored and the size it is drawn at, and Show, which brings the session's board of mockups forward at that version. The
/// name and title are read from the call's arguments when they are whole; the version and size from what the call stored, read once
/// from the Host. Every word is the model's, shown as text.
/// </summary>
public sealed partial class MockupBlock : TranscriptBlock
{
    private WorkRow.CallKey? _call;
    private CallResults? _results;

    internal MockupBlock(string turnId, string key)
        : base(turnId, key)
    {
        AutomationId = $"conversation.mockup.{turnId}.{key}";
    }

    /// <summary>The mockup's name, as the model gave it.</summary>
    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    /// <summary>Its title; its name when it has none.</summary>
    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    /// <summary>The version the call stored; 0 until read.</summary>
    [ObservableProperty]
    public partial int Version { get; private set; }

    /// <summary>The size it is drawn at, for example <c>640x480</c>, or <c>960 wide</c> for one as tall as its content; empty until read.</summary>
    [ObservableProperty]
    public partial string Size { get; private set; } = string.Empty;

    /// <summary>Why the last Show brought nothing forward, when the pane could not say it; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Line), nameof(AutomationName))]
    public partial string? Problem { get; private set; }

    /// <summary>The line under the title, for example <c>home · version 2 · 960x600</c>, or why the last Show failed.</summary>
    public string Line => Problem ?? string.Join(" · ", ((string[])[Name, Version > 0 ? string.Create(CultureInfo.CurrentCulture, $"version {Version}") : string.Empty, Size]).Where(static part => part.Length > 0));

    /// <summary>What a screen reader says for the card.</summary>
    public string AutomationName => "Mockup " + Title + ": " + Line;

    /// <summary>The automation id of the card.</summary>
    public string AutomationId { get; }

    /// <summary>Whether Show can bring it forward: its version is known and the app has a pane.</summary>
    public bool CanShow => Version > 0 && _results?.ShowMockup is not null;

    /// <summary>The read of what the call stored, once begun; done at once until then.</summary>
    internal Task Reading { get; private set; } = Task.CompletedTask;

    /// <summary>Brings the session's board of mockups forward at this version.</summary>
    public void Show()
    {
        if (CanShow)
        {
            Showing = ShowAsync(_results!.ShowMockup!);
        }
    }

    /// <summary>The last Show, once begun; done at once until then.</summary>
    internal Task Showing { get; private set; } = Task.CompletedTask;

    private async Task ShowAsync(Func<string, int, Task<string?>> show)
    {
        try
        {
            Problem = await show(Name, Version).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // The session closed while it was being shown: there is no card to tell.
        }
    }

    /// <summary>Shows <paramref name="call"/>, made in answer to request <paramref name="request"/>, and reads what it stored once.</summary>
    internal void Show(ToolCallItem call, int request, CallResults? results)
    {
        if (Name.Length == 0)
        {
            (string name, string title) = Read(call);
            Name = name;
            Title = title.Length > 0 ? title : name;
            Changed();
        }

        _results = results ?? _results;
        if (_call is null && results is not null && request > 0)
        {
            _call = new WorkRow.CallKey(call.TurnId, call.CallId, request, call.Tool);
            Reading = results.ReadAsync(this, _call);
        }
    }

    /// <summary>What the call stored, as the Host read it; nothing changes when it could not be read.</summary>
    internal void Took(WorkRow.CallKey call, string? data)
    {
        if (!Equals(call, _call) || data is null)
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(data);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("mockup", out JsonElement mockup) || mockup.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (Text(mockup, "name") is { Length: > 0 } name)
            {
                Name = name;
            }

            Title = Text(mockup, "title") is { Length: > 0 } title ? title : Name;
            Version = Number(mockup, "version");
            int width = Number(mockup, "width");
            int height = Number(mockup, "height");
            bool measured = mockup.TryGetProperty("measured", out JsonElement tall) && tall.ValueKind == JsonValueKind.True;
            Size = width <= 0 ? string.Empty
                : measured ? string.Create(CultureInfo.InvariantCulture, $"{width} wide")
                : height > 0 ? string.Create(CultureInfo.InvariantCulture, $"{width}x{height}") : string.Empty;
            Changed();
        }
        catch (JsonException)
        {
            // What the call stored is not a mockup's: the card keeps what its arguments said.
        }
    }

    /// <summary>The name and title from the call's arguments, when they are whole; else its summary as the name.</summary>
    private static (string Name, string Title) Read(ToolCallItem call)
    {
        try
        {
            using var document = JsonDocument.Parse(call.Arguments);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                return (Text(document.RootElement, "name") is { Length: > 0 } name ? name : call.Summary, Text(document.RootElement, "title"));
            }
        }
        catch (JsonException)
        {
            // Arguments cut by the Host: the summary names the mockup.
        }

        return (call.Summary, string.Empty);
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(Line));
        OnPropertyChanged(nameof(AutomationName));
        OnPropertyChanged(nameof(CanShow));
    }

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static int Number(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : 0;
}
