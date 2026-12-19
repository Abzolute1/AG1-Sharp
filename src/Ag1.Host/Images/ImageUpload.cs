using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;

namespace Ag1.Host.Images;

/// <summary>At most one incomplete photo per owner connection. No file names, paths, disk buffers or remote requests.</summary>
internal sealed class ImageUpload(TimeProvider clock) : IDisposable
{
    private readonly Lock _gate = new();
    private ImagePrepareBody? _first;
    private ITimer? _expiry;

    public EmptyBody Stage(ImagePrepareBody part)
    {
        if (part.Transfer is not > 0 || part.File.Length is < (ImageStudio.MaxFileBytes / 2) or > ImageStudio.MaxPartBytes
            || ImageBytes.Sniff(part.File.Span) is null)
        {
            throw Invalid();
        }

        lock (_gate)
        {
            Clear();
            _first = part;
            _expiry = clock.CreateTimer(Expire, part, TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan);
        }

        return new EmptyBody();
    }

    public ImagePrepareBody Complete(ImagePrepareBody part)
    {
        if (part.Transfer is null)
        {
            return part.File.Length <= ImageStudio.MaxFileBytes ? part : throw Invalid();
        }

        ReadOnlyMemory<byte> head;
        lock (_gate)
        {
            if (_first is not { } first || first.Transfer != part.Transfer)
            {
                throw Invalid();
            }

            head = first.File;
            Clear();
        }

        if (part.File.Length > ImageStudio.MaxPartBytes || (part.File.Length - head.Length) is < 0 or > 1)
        {
            throw Invalid();
        }

        byte[] joined = new byte[head.Length + part.File.Length];
        head.CopyTo(joined);
        part.File.CopyTo(joined.AsMemory(head.Length));
        return new ImagePrepareBody(joined);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            Clear();
        }
    }

    private void Expire(object? pending)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_first, pending))
            {
                Clear();
            }
        }
    }

    private void Clear()
    {
        _expiry?.Dispose();
        _expiry = null;
        _first = null;
    }

    private static Ag1Exception Invalid() =>
        new(ErrorCodes.PreconditionViolated, "The picture could not be opened. Choose one still image up to 20 MB and try again.");
}
