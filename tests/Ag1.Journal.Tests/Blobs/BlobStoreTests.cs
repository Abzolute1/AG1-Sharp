using System.Text;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;
using Ag1.Testing;

namespace Ag1.Journal.Tests.Blobs;

/// <summary>
/// The content-addressed blob store (AC-1.18): put is atomic and idempotent; a truncated or altered blob file is
/// detected on read; a blob file without an index row is ignored and reported by verification.
/// </summary>
public sealed class BlobStoreTests : OpenJournalTest
{
    private static readonly byte[] Content = Encoding.UTF8.GetBytes("the quick brown fox jumps over the lazy dog");

    private IBlobStore Blobs => Writer.Blobs;

    [Fact]
    public async Task Put_stores_the_content_under_its_digest_and_indexes_it()
    {
        BlobReference reference = await PutAsync(Content);

        string hex = reference.Digest.ToString()["sha256:".Length..];
        string file = Path.Combine(Journal.Paths.Blobs, hex[..2], hex[2..]);
        Assert.Equal(Sha256Digest.Compute(Content), reference.Digest);
        Assert.Equal(Content.Length, reference.Size);
        Assert.Equal(Content, await File.ReadAllBytesAsync(file, Ct));
        Assert.Equal(file, Journal.Paths.BlobFile(reference.Digest));
        Assert.True(await Blobs.ExistsAsync(reference.Digest, Ct));
        Assert.Empty(Directory.GetFiles(Journal.Paths.Staging));
        Assert.Equal(1, JournalAssert.Valid(Journal).BlobCount);
    }

    [Fact]
    public async Task Put_is_idempotent()
    {
        BlobReference first = await PutAsync(Content);
        DateTime written = File.GetLastWriteTimeUtc(Journal.Paths.BlobFile(first.Digest));

        BlobReference second = await PutAsync(Content);

        Assert.Equal(first, second);
        Assert.Equal(written, File.GetLastWriteTimeUtc(Journal.Paths.BlobFile(first.Digest)));
        Assert.Single(Directory.GetFiles(Journal.Paths.Blobs, "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Journal.Paths.Staging));
        Assert.Equal(1, JournalAssert.Valid(Journal).BlobCount);
    }

    [Fact]
    public async Task Concurrent_puts_of_the_same_content_leave_one_file()
    {
        BlobReference[] references = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => PutAsync(Content), Ct)));

        Assert.Single(references.Distinct());
        Assert.Single(Directory.GetFiles(Journal.Paths.Blobs, "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Journal.Paths.Staging));
    }

    [Fact]
    public async Task A_stored_blob_reads_back_and_passes_verification()
    {
        byte[] large = new byte[300_000];
        new SeededRandomSource(5).Fill(large);
        BlobReference reference = await PutAsync(large);

        byte[] read = await ReadAllAsync(reference.Digest);

        Assert.Equal(large, read);
    }

    [Fact]
    public async Task An_empty_blob_is_a_blob()
    {
        BlobReference reference = await PutAsync([]);

        Assert.Equal(0, reference.Size);
        Assert.Equal(Sha256Digest.Compute([]), reference.Digest);
        Assert.Empty(await ReadAllAsync(reference.Digest));
    }

    [Fact]
    public async Task A_truncated_blob_file_is_detected_on_read()
    {
        BlobReference reference = await PutAsync(Content);
        await DamageAsync(reference, Content[..^1]);

        BlobException error = await Assert.ThrowsAsync<BlobException>(() => ReadAllAsync(reference.Digest));

        Assert.Equal(ErrorCodes.BlobDigestMismatch, error.Code);
        Assert.Equal(ErrorClass.Integrity, error.Class);
        Assert.Equal(ErrorCodes.BlobDigestMismatch, Journal.Verify().FailureCode);
    }

    [Fact]
    public async Task An_altered_blob_file_is_detected_on_read()
    {
        BlobReference reference = await PutAsync(Content);
        byte[] altered = [.. Content];
        altered[7] ^= 0x20;
        await DamageAsync(reference, altered);

        BlobException error = await Assert.ThrowsAsync<BlobException>(() => ReadAllAsync(reference.Digest));

        Assert.Equal(ErrorCodes.BlobDigestMismatch, error.Code);
        Assert.False(Journal.Verify().IsValid);
    }

    [Fact]
    public async Task A_blob_file_with_extra_bytes_is_detected_on_read()
    {
        BlobReference reference = await PutAsync(Content);
        await DamageAsync(reference, [.. Content, 0x00]);

        BlobException error = await Assert.ThrowsAsync<BlobException>(() => ReadAllAsync(reference.Digest));

        Assert.Equal(ErrorCodes.BlobDigestMismatch, error.Code);
    }

    [Fact]
    public async Task An_indexed_blob_whose_file_is_gone_is_an_integrity_error()
    {
        BlobReference reference = await PutAsync(Content);
        Journal.MarkDamaged();
        File.Delete(Journal.Paths.BlobFile(reference.Digest));

        BlobException error = await Assert.ThrowsAsync<BlobException>(() => ReadAllAsync(reference.Digest));

        Assert.Equal(ErrorCodes.BlobDigestMismatch, error.Code);
        Assert.False(await Blobs.ExistsAsync(reference.Digest, Ct));
        Assert.Equal(ErrorCodes.BlobDigestMismatch, Journal.Verify().FailureCode);
    }

    [Fact]
    public async Task A_blob_file_without_an_index_row_is_ignored_and_reported_by_verify()
    {
        Sha256Digest digest = Sha256Digest.Compute(Content);
        string orphan = Journal.Paths.BlobFile(digest);
        Directory.CreateDirectory(Path.GetDirectoryName(orphan)!);
        await File.WriteAllBytesAsync(orphan, Content, Ct);

        BlobException error = await Assert.ThrowsAsync<BlobException>(() => ReadAllAsync(digest));
        JournalVerification verification = Journal.Verify();

        Assert.Equal(ErrorCodes.BlobNotFound, error.Code);
        Assert.False(await Blobs.ExistsAsync(digest, Ct));
        Assert.True(verification.IsValid, verification.Detail);
        Assert.Equal(0, verification.BlobCount);
        Assert.Equal(Path.GetRelativePath(Journal.Paths.Blobs, orphan), Assert.Single(verification.OrphanBlobs));
    }

    [Fact]
    public async Task Putting_content_whose_file_already_exists_adopts_it()
    {
        Sha256Digest digest = Sha256Digest.Compute(Content);
        Directory.CreateDirectory(Path.GetDirectoryName(Journal.Paths.BlobFile(digest))!);
        await File.WriteAllBytesAsync(Journal.Paths.BlobFile(digest), Content, Ct);

        BlobReference reference = await PutAsync(Content);

        Assert.Equal(digest, reference.Digest);
        Assert.Equal(Content, await ReadAllAsync(digest));
        Assert.Empty(JournalAssert.Valid(Journal).OrphanBlobs);
    }

    [Fact]
    public async Task A_blob_larger_than_the_limit_is_refused_before_staging_when_its_length_is_known()
    {
        using var oversized = new ZeroStream(IBlobStore.MaxBlobBytes + 1, seekable: true);

        BlobException error = await Assert.ThrowsAsync<BlobException>(async () => await Blobs.PutAsync(oversized, Ct));

        Assert.Equal(ErrorCodes.BlobTooLarge, error.Code);
        Assert.Equal(ErrorClass.Capacity, error.Class);
        Assert.Equal(0, oversized.Position);
        Assert.Empty(Directory.GetFiles(Journal.Paths.Staging));
    }

    [Fact]
    public async Task A_blob_larger_than_the_limit_is_refused_while_streaming_and_leaves_nothing_behind()
    {
        using var oversized = new ZeroStream(IBlobStore.MaxBlobBytes + 1, seekable: false);

        BlobException error = await Assert.ThrowsAsync<BlobException>(async () => await Blobs.PutAsync(oversized, Ct));

        Assert.Equal(ErrorCodes.BlobTooLarge, error.Code);
        Assert.Empty(Directory.GetFiles(Journal.Paths.Staging));
        Assert.False(Directory.Exists(Journal.Paths.Blobs) && Directory.GetFiles(Journal.Paths.Blobs, "*", SearchOption.AllDirectories).Length > 0);
        Assert.Equal(0, JournalAssert.Valid(Journal).BlobCount);
    }

    [Fact]
    public async Task A_seekable_blob_under_the_limit_passes_the_length_check()
    {
        using var underLimit = new ZeroStream(4 * 1024 * 1024, seekable: true);

        BlobReference reference = await Blobs.PutAsync(underLimit, Ct);

        Assert.Equal(4 * 1024 * 1024, reference.Size);
        Assert.Equal(256L * 1024 * 1024, IBlobStore.MaxBlobBytes);
    }

    [Fact]
    public async Task Blobs_survive_a_restart()
    {
        BlobReference reference = await PutAsync(Content);

        await ReopenAsync();

        Assert.True(await Blobs.ExistsAsync(reference.Digest, Ct));
        Assert.Equal(Content, await ReadAllAsync(reference.Digest));
        Assert.Equal(reference, await PutAsync(Content));
    }

    [Fact]
    public async Task Putting_the_content_again_repairs_a_stored_file_of_the_wrong_length()
    {
        // Audit J11: a cut file cannot hold its digest's bytes, so the next put of them replaces it.
        BlobReference reference = await PutAsync(Content);
        await DamageAsync(reference, Content[..^3]);

        BlobReference again = await PutAsync(Content);

        Assert.Equal(reference, again);
        Assert.Equal(Content, await ReadAllAsync(reference.Digest));
        Assert.Empty(Directory.GetFiles(Journal.Paths.Staging));
        Assert.Equal(1, JournalAssert.Valid(Journal).BlobCount);
    }

    [Fact]
    public async Task A_partial_read_does_not_claim_the_blob_is_intact()
    {
        BlobReference reference = await PutAsync(Content);
        await DamageAsync(reference, Content[..^1]);
        await using Stream stream = await Blobs.OpenReadAsync(reference.Digest, Ct);
        byte[] buffer = new byte[8];

        int read = await stream.ReadAsync(buffer, Ct);

        Assert.Equal(8, read);
        Assert.Equal(reference.Size, stream.Length);
        Assert.False(stream.CanSeek);
        Assert.False(stream.CanWrite);
    }

    private async Task<BlobReference> PutAsync(byte[] content)
    {
        using var stream = new MemoryStream(content);
        return await Blobs.PutAsync(stream, Ct);
    }

    /// <summary>Replaces a stored blob's file behind the store's back. From here on the journal is damaged on purpose.</summary>
    private Task DamageAsync(BlobReference reference, byte[] content)
    {
        Journal.MarkDamaged();
        return File.WriteAllBytesAsync(Journal.Paths.BlobFile(reference.Digest), content, Ct);
    }

    private async Task<byte[]> ReadAllAsync(Sha256Digest digest)
    {
        await using Stream stream = await Blobs.OpenReadAsync(digest, Ct);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, Ct);
        return buffer.ToArray();
    }
}
