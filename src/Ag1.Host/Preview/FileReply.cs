using System.Globalization;
using System.Text;

namespace Ag1.Host.Preview;

/// <summary>
/// One reply of the preview's file server (plan revision 167): a status, and a file's bytes for a GET that found one; or, for the harness's
/// own addresses (plan revision 177), bytes of its own with a policy of their own, or a reply that comes later.
/// </summary>
internal sealed class FileReply
{
    private FileReply(int code, string reason, FileStream? file, string? type, string? location, bool headOnly)
    {
        Code = code;
        Reason = reason;
        File = file;
        Type = type;
        Location = location;
        HeadOnly = headOnly;
    }

    /// <summary>The status code.</summary>
    public int Code { get; }

    /// <summary>The status's words.</summary>
    public string Reason { get; }

    /// <summary>The file served, for a 200; owned by the reply until it is written.</summary>
    public FileStream? File { get; }

    /// <summary>The bytes served, for a 200 of the harness's own.</summary>
    public byte[]? Body { get; private init; }

    /// <summary>The file's content type.</summary>
    public string? Type { get; }

    /// <summary>Where a 301 sends the browser: a folder's own address, ending in a slash.</summary>
    public string? Location { get; }

    /// <summary>Whether only the head is sent (HEAD).</summary>
    public bool HeadOnly { get; private init; }

    /// <summary>The page's rules for this reply alone, in place of the server's; null for the server's.</summary>
    public string? Policy { get; private init; }

    /// <summary>
    /// The reply that comes later, given a token that ends when the browser goes away; null for a reply that is ready. The server waits
    /// for it, then writes what it gives.
    /// </summary>
    public Func<CancellationToken, Task<FileReply>>? Later { get; private init; }

    /// <summary>A reply with a status and no body but its words.</summary>
    public static FileReply Status(int code, string reason) => new(code, reason, null, null, null, headOnly: false);

    /// <summary>A file, whole.</summary>
    public static FileReply Of(FileStream file, string type, bool headOnly) => new(200, "OK", file, type, null, headOnly);

    /// <summary>A folder asked for without its slash: its address with one.</summary>
    public static FileReply Moved(string location) => new(301, "Moved Permanently", null, null, location, headOnly: false);

    /// <summary>Bytes of the harness's own, of <paramref name="type"/>, under <paramref name="policy"/> when given.</summary>
    public static FileReply Bytes(byte[] body, string type, string? policy = null) => new(200, "OK", null, type, null, headOnly: false) { Body = body, Policy = policy };

    /// <summary>JSON of the harness's own.</summary>
    public static FileReply Json(byte[] body) => Bytes(body, "application/json; charset=utf-8");

    /// <summary>A reply that <paramref name="later"/> makes once it is ready.</summary>
    public static FileReply Waiting(Func<CancellationToken, Task<FileReply>> later) => new(200, "OK", null, null, null, headOnly: false) { Later = later };

    /// <summary>The same reply, for a HEAD: only its head is sent.</summary>
    public FileReply AsHead() => File is not null || Later is not null ? this : new FileReply(Code, Reason, null, Type, Location, headOnly: true) { Body = Body, Policy = Policy };

    /// <summary>Writes the reply and closes the file; every reply closes its connection.</summary>
    public async Task WriteAsync(Stream stream, string policy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            byte[] body = Body ?? (File is null && Code != 204 ? Encoding.UTF8.GetBytes(Reason + "\n") : []);
            long length = File?.Length ?? body.Length;
            var head = new StringBuilder();
            head.Append(CultureInfo.InvariantCulture, $"HTTP/1.1 {Code} {Reason}\r\n");
            if (Code != 204)
            {
                head.Append("Content-Type: ").Append(Type ?? "text/plain; charset=utf-8").Append("\r\n");
                head.Append(CultureInfo.InvariantCulture, $"Content-Length: {length}\r\n");
            }

            head.Append("Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n");
            head.Append("Content-Security-Policy: ").Append(Policy ?? policy).Append("\r\n");
            if (Location is not null)
            {
                head.Append("Location: ").Append(Location).Append("\r\n");
            }

            head.Append("Connection: close\r\n\r\n");
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), cancellationToken).ConfigureAwait(false);
            if (HeadOnly || Code == 204)
            {
                return;
            }

            if (File is not null)
            {
                await File.CopyToAsync(stream, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (File is not null)
            {
                await File.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}
