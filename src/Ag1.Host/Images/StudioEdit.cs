using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.Images;

/// <summary>
/// Fits the source into a supported model shape without stretching it. An edit keeps the working canvas size
/// and the exact untouched pixels even when a provider changes the entire picture or blurs the mask boundary.
/// </summary>
internal sealed class StudioEdit
{
    private readonly StudioPixels _source;
    private readonly byte[]? _selection;
    private readonly int _left;
    private readonly int _top;
    private readonly int _width;
    private readonly int _height;

    private StudioEdit(StudioPixels source, byte[]? selection, int width, int height)
    {
        _source = source;
        _selection = selection;
        double fit = Math.Min((double)width / source.Width, (double)height / source.Height);
        _width = Math.Clamp((int)Math.Round(fit * source.Width), 1, width);
        _height = Math.Clamp((int)Math.Round(fit * source.Height), 1, height);
        _left = (width - _width) / 2;
        _top = (height - _height) / 2;
    }

    /// <summary>Sanitized PNG sent as the input image.</summary>
    public byte[] Input { get; private set; } = [];

    /// <summary>Transparent means editable for OpenAI. White means editable for WebUI.</summary>
    public byte[]? Mask { get; private set; }

    public static async Task<StudioEdit?> PrepareAsync(ImageRenderBody request, CancellationToken cancellationToken)
    {
        if (request.Source is not { } file)
        {
            return request.Mask is null ? null : throw BadMask();
        }

        // A painted mask is tied to a confirmed PNG canvas. A regular chat may carry a photograph.
        StudioPixels source = request.Mask is null
            ? (await StudioPixels.FitAsync(file).ConfigureAwait(false)).Pixels
            : await StudioPixels.SourceAsync(file.ToArray()).ConfigureAwait(false);
        if (request.Mask is { } mask && (mask.Length != source.Width * source.Height
            || !mask.Span.Contains(byte.MaxValue) || mask.Span.ContainsAnyExcept((byte)0, byte.MaxValue)))
        {
            throw BadMask();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var edit = new StudioEdit(source, request.Mask?.ToArray(), request.Width, request.Height);
        StudioPixels fitted = await source.ResizeAsync(edit._width, edit._height).ConfigureAwait(false);
        edit.Input = await edit.Extend(fitted, request.Width, request.Height).EncodeAsync().ConfigureAwait(false);
        if (request.Mask is not null)
        {
            edit.Mask = await edit.ProjectMask(request.Width, request.Height, request.Service is ImageStudio.OpenAi).EncodeAsync().ConfigureAwait(false);
        }

        return edit;
    }

    public async Task<StudioPixels> FinishAsync(StudioPixels output, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] crop = new byte[_width * _height * 4];
        for (int y = 0; y < _height; y++)
        {
            Buffer.BlockCopy(output.Data, ((_top + y) * output.Width + _left) * 4, crop, y * _width * 4, _width * 4);
        }

        StudioPixels restored = await new StudioPixels(_width, _height, crop).ResizeAsync(_source.Width, _source.Height).ConfigureAwait(false);
        if (_selection is not null)
        {
            StudioBlend.Apply(_source, restored, _selection, cancellationToken);
        }

        return restored;
    }

    private StudioPixels Extend(StudioPixels fitted, int width, int height)
    {
        if (_width == width && _height == height)
        {
            return fitted;
        }

        // Repeat edge pixels into the padding. The padding is never part of the saved image.
        byte[] result = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int row = Math.Clamp(y - _top, 0, _height - 1) * _width;
            for (int x = 0; x < width; x++)
            {
                int pos = row + Math.Clamp(x - _left, 0, _width - 1);
                fitted.Data.AsSpan(pos * 4, 4).CopyTo(result.AsSpan((y * width + x) * 4, 4));
            }
        }

        return new StudioPixels(width, height, result);
    }

    private StudioPixels ProjectMask(int width, int height, bool alpha)
    {
        byte[] result = new byte[width * height * 4];
        for (int i = 3; i < result.Length; i += 4)
        {
            result[i] = byte.MaxValue;
        }

        // Project the full source pixel area, so even a one-pixel brush mark survives scaling down.
        for (int y = 0; y < _source.Height; y++)
        {
            int first = _top + (y * _height / _source.Height);
            int last = _top + ((((y + 1) * _height) - 1) / _source.Height);
            for (int x = 0; x < _source.Width; x++)
            {
                if (_selection![(y * _source.Width) + x] == 0)
                {
                    continue;
                }

                int left = _left + (x * _width / _source.Width);
                int right = _left + ((((x + 1) * _width) - 1) / _source.Width);
                for (int row = first; row <= last; row++)
                {
                    for (int column = left; column <= right; column++)
                    {
                        int pos = ((row * width) + column) * 4;
                        if (alpha)
                        {
                            result[pos + 3] = 0;
                        }
                        else
                        {
                            result.AsSpan(pos, 3).Fill(byte.MaxValue);
                        }
                    }
                }
            }
        }

        return new StudioPixels(width, height, result);
    }

    private static Ag1Exception BadMask() =>
        new(ErrorCodes.ProviderRejected, "Paint an area on the current image, or choose to edit the whole image.");
}
