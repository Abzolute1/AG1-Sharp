using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>Local edit history for one draft. The conversation stores completed results independently.</summary>
public sealed class ImageVersions
{
    /// <summary>Keep the most recent canvases, independent of provider or connection.</summary>
    public const int Limit = 5;

    private readonly List<Version> _images = [];

    private Version? Selected => Index < Count ? _images[Index] : null;

    public int Index { get; private set; }

    public int Count => _images.Count;

    public ImageCanvasBody? Current => Selected?.Image;

    public ImageSelection? Selection => Selected?.Selection;

    public bool Unsaved => _images.Any(static frame => frame.Unsaved);

    public bool WouldDiscard => Count == Limit && _images[0].Unsaved;

    public bool CanGoBack => Index > 0;

    public bool CanGoForward => Index + 1 < Count;

    public void Save() => Selected?.Unsaved = false;

    /// <summary>A blank prompt consumes no history slot or saved image. Back returns to the last canvas.</summary>
    public void StartNew() => Index = Count;

    public void Add(ImageCanvasBody image, bool generated)
    {
        ArgumentNullException.ThrowIfNull(image);
        var next = new Version(image, generated);
        if (_images.Count == Limit)
        {
            _images.RemoveAt(0);
        }

        _images.Add(next);
        Index = Count - 1;
    }

    public void Move(int change)
    {
        if ((change < 0 && CanGoBack) || (change > 0 && CanGoForward))
        {
            Index += Math.Sign(change);
        }
    }

    /// <summary>A snapshot for one click. No earlier prompt or earlier consent is stored in history.</summary>
    public ImageRenderBody Request(bool cloud, string prompt, (int Width, int Height) size, int port, string model, bool confirmed, bool useCurrent = true) =>
        new(cloud ? ImageStudio.OpenAi : ImageStudio.Local, prompt.Trim(), size.Width, size.Height,
            Port: cloud ? null : port, Model: cloud ? model.Trim() : null, SendToOpenAi: cloud && confirmed,
            Source: useCurrent ? Current?.Png : null, Mask: useCurrent ? Selection?.Snapshot() : null);

    private sealed class Version(ImageCanvasBody image, bool generated)
    {
        public ImageCanvasBody Image { get; } = image;

        public ImageSelection Selection { get; } = new(image.Width, image.Height);

        public bool Unsaved { get; set; } = generated;
    }
}
