using System.Text;
using Ag1.Domain.Errors;

namespace Ag1.Host.GitHub.Git;

/// <summary>
/// GitHub's answer to a fetch (gitprotocol-pack, "Packfile Data"): an <c>ACK</c> or <c>NAK</c>, then the pack, on band 1 with
/// side-band-64k or as it is without. The pack is written, unread, to a new file of the Host's choosing; git in the container reads it.
/// </summary>
internal static class GitPackReceiver
{
    /// <summary>Writes the pack in <paramref name="body"/> to the new file <paramref name="path"/>; returns its size.</summary>
    /// <exception cref="Ag1Exception">GitHub said it failed, the answer was not a pack, or the pack is larger than <paramref name="most"/>.</exception>
    public static async Task<long> ReceiveAsync(Stream body, string path, bool banded, long most, CancellationToken cancellationToken)
    {
        FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, FileOptions.Asynchronous);
        bool kept = false;
        try
        {
            await using (file.ConfigureAwait(false))
            {
                long written = banded ? await BandedAsync(body, file, most, cancellationToken).ConfigureAwait(false) : await PlainAsync(body, file, most, cancellationToken).ConfigureAwait(false);
                if (written < 32)
                {
                    throw Failed("GitHub's answer to the fetch held no pack.");
                }

                kept = true;
                return written;
            }
        }
        catch (InvalidDataException unreadable)
        {
            throw Failed(unreadable.Message);
        }
        finally
        {
            if (!kept)
            {
                File.Delete(path);
            }
        }
    }

    private static async Task<long> BandedAsync(Stream body, FileStream file, long most, CancellationToken cancellationToken)
    {
        long written = 0;
        while (await GitPackets.ReadAsync(body, cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (line.Length == 0 || line[0] is (byte)'A' or (byte)'N')
            {
                // A flush, or GitHub's ACK or NAK before the pack.
                continue;
            }

            switch (line[0])
            {
                case 1:
                    if (written == 0 && !line.AsSpan(1).StartsWith("PACK"u8))
                    {
                        throw Failed("GitHub's answer to the fetch is not a pack.");
                    }

                    written += line.Length - 1;
                    if (written > most)
                    {
                        throw Failed(TooLarge(most));
                    }

                    await file.WriteAsync(line.AsMemory(1), cancellationToken).ConfigureAwait(false);
                    break;
                case 3:
                    throw Failed("GitHub could not send the pack: " + Clean(Encoding.UTF8.GetString(line.AsSpan(1))));
                default:
                    break;
            }
        }

        return written;
    }

    private static async Task<long> PlainAsync(Stream body, FileStream file, long most, CancellationToken cancellationToken)
    {
        // Without a side band, the ACK or NAK is a packet line and the pack follows as it is.
        if (await GitPackets.ReadAsync(body, cancellationToken).ConfigureAwait(false) is not { Length: > 0 })
        {
            throw Failed("GitHub's answer to the fetch held no pack.");
        }

        byte[] buffer = new byte[64 * 1024];
        long written = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            written += read;
            if (written > most)
            {
                throw Failed(TooLarge(most));
            }

            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        return written;
    }

    private static string TooLarge(long most) => $"What GitHub sent is larger than {most / (1024 * 1024)} MB, more than AG1 Sharp takes in one fetch; nothing was kept. Fetch one branch at a time, or clone it yourself.";

    private static string Clean(string text) => new([.. text.Where(static c => !char.IsControl(c)).Take(300)]);

    private static Ag1Exception Failed(string message) => new(ErrorCodes.GitHubGitFailed, message);
}
