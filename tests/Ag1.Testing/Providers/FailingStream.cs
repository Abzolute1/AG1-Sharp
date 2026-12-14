namespace Ag1.Testing.Providers;

/// <summary>A body that hands out its bytes, then fails as a broken connection does.</summary>
public sealed class FailingStream(byte[] bytes) : MemoryStream(bytes)
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int read = await base.ReadAsync(buffer, cancellationToken);
        return read > 0 ? read : throw new IOException("The connection was reset.");
    }
}
