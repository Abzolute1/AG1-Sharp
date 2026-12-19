using Ag1.Contracts.Ipc;

namespace Ag1.Desktop.Presentation.Conversation;

/// <summary>
/// A binary inpaint mask at the working image's own resolution. Brush strokes follow the line between pointer events.
/// Each completed stroke is one undo. A selection is independent from the image beneath it.
/// </summary>
public sealed class ImageSelection
{
    private const int MaxUndo = 8;
    private readonly List<(byte[] Mask, int Count)> _history = [];
    private byte[] _mask;
    private int _x;
    private int _y;
    private int _radius;
    private bool _erase;

    public ImageSelection(int width, int height)
    {
        if (width is <= 0 or > ImageStudio.MaxSide || height is <= 0 or > ImageStudio.MaxSide || width * height > ImageStudio.MaxPixels)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        Width = width;
        Height = height;
        _mask = new byte[width * height];
    }

    public int Width { get; }

    public int Height { get; }

    public int Count { get; private set; }

    public bool CanUndo => _history.Count > 0;

    public bool Drawing => _radius > 0;

    /// <summary>Zero preserves the original pixel. The selected area has value 255.</summary>
    public ReadOnlyMemory<byte> Pixels => _mask;

    /// <summary>One snapshot for an outbound request, or no selection when editing the whole picture.</summary>
    public ReadOnlyMemory<byte>? Snapshot() => Count == 0 ? (ReadOnlyMemory<byte>?)null : new ReadOnlyMemory<byte>(_mask.ToArray());

    /// <summary>Start a new brush or eraser stroke at a point on the image, in canvas pixels.</summary>
    public void Begin(int x, int y, int radius, bool erase)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height)
        {
            throw new ArgumentOutOfRangeException(nameof(x));
        }

        End();
        Remember();
        _radius = Math.Clamp(radius, 1, 192);
        _erase = erase;
        _x = x;
        _y = y;
        Stamp(x, y);
    }

    public void Move(int x, int y)
    {
        if (!Drawing)
        {
            return;
        }

        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        int dx = x - _x, dy = y - _y;
        int length = Math.Max(Math.Abs(dx), Math.Abs(dy));
        int step = Math.Max(1, _radius / 3);
        int steps = (length + step - 1) / step;
        for (int index = 1; index <= steps; index++)
        {
            Stamp(_x + (dx * index / steps), _y + (dy * index / steps));
        }

        _x = x;
        _y = y;
    }

    public void End()
    {
        if (Drawing && Count == _history[^1].Count)
        {
            // A stroke changes pixels in one direction only. Equal counts mean a no-op.
            _history.RemoveAt(_history.Count - 1);
        }

        TrimHistory();
        _radius = 0;
    }

    public void Undo()
    {
        End();
        if (CanUndo)
        {
            (_mask, Count) = _history[^1];
            _history.RemoveAt(_history.Count - 1);
        }
    }

    public void Clear()
    {
        End();
        if (Count > 0)
        {
            Remember();
            TrimHistory();
            Array.Clear(_mask);
            Count = 0;
        }
    }

    private void Remember() => _history.Add((_mask.ToArray(), Count));

    private void TrimHistory()
    {
        if (_history.Count > MaxUndo)
        {
            _history.RemoveAt(0);
        }
    }

    private void Stamp(int x, int y)
    {
        int bottom = Math.Min(Height - 1, y + _radius);
        for (int row = Math.Max(0, y - _radius); row <= bottom; row++)
        {
            int dy = row - y;
            int arm = (int)Math.Sqrt((_radius * _radius) - (dy * dy));
            int left = Math.Max(x - arm, 0);
            int right = Math.Min(x + arm, Width - 1);
            Span<byte> ink = _mask.AsSpan((row * Width) + left, right - left + 1);
            int old = ink.Count(byte.MaxValue);
            Count += _erase ? -old : ink.Length - old;
            ink.Fill(_erase ? (byte)0 : byte.MaxValue);
        }
    }
}
