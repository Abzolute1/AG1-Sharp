using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>Images belong to an open editor, not to a conversation. Only a save or attach makes a copy outside the editor.</summary>
public sealed class ImageVersions
{
    /// <summary>Keep the most recent canvases, independent of provider or connection.</summary>
    public const int Limit = 5;

    private readonly List<Version> _images = [new(null, generated: false)];

    public int Index { get; private set; }

    public int Count => _images.Count;

    public ImageCanvasBody? Current => _images[Index].Image;

    public ImageSelection? Selection => _images[Index].Selection;

    public bool Unsaved => _images.Any(static frame => frame.Unsaved);

    public bool WouldDiscard => Count == Limit && _images[0].Unsaved;

    public bool CanGoBack => Index > 0;

    public bool CanGoForward => Index + 1 < Count;

    public void Save() => _images[Index].Unsaved = false;

    public void Add(ImageCanvasBody? image, bool generated)
    {
        var next = new Version(image, generated);
        if (_images.Count == Limit)
        {
            _images.RemoveAt(0);
        }

        _images.Add(next);
        Index = Count - 1;
    }

    public void Move(int change) => Index = Math.Clamp(Index + Math.Sign(change), 0, Count - 1);

    /// <summary>A snapshot for one click. No earlier prompt or earlier consent is stored in history.</summary>
    public ImageRenderBody Request(bool cloud, string prompt, (int Width, int Height) size, int port, string model, bool confirmed) =>
        new(cloud ? ImageStudio.OpenAi : ImageStudio.Local, prompt.Trim(), size.Width, size.Height,
            Port: cloud ? null : port, Model: cloud ? model.Trim() : null, SendToOpenAi: cloud && confirmed,
            Source: Current?.Png, Mask: Selection?.Snapshot());

    private sealed class Version(ImageCanvasBody? image, bool generated)
    {
        public ImageCanvasBody? Image { get; } = image;

        public ImageSelection? Selection { get; } = image is null ? null : new ImageSelection(image.Width, image.Height);

        public bool Unsaved { get; set; } = image is not null && generated;
    }
}
