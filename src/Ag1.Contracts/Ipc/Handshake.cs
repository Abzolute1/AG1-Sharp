using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Ag1.Contracts.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// The hello exchange (design spec §7.5): each side sends <c>hello</c>; the host answers <c>hello_ack</c> with
/// the version both will use. Whether a role is allowed on a channel is the host's decision, not the codec's.
/// </summary>
public static class Handshake
{
    private const int MaxVersionsOffered = 16;
    private const int MaxTokenLength = 128;

    /// <summary>Builds a hello envelope with a fresh nonce.</summary>
    public static Envelope CreateHello(ulong id, string role, string buildId, IRandomSource random)
    {
        var hello = new Hello(IpcProtocol.Name, IpcProtocol.SupportedVersions, role, buildId, NewNonce(random));
        Validate(hello);
        return new Envelope(EnvelopeKind.Hello, id, Body: ToBody(hello, IpcJsonContext.Default.Hello));
    }

    /// <summary>Builds a hello_ack envelope with a fresh session nonce.</summary>
    public static Envelope CreateHelloAck(ulong id, int version, IRandomSource random)
    {
        var ack = new HelloAck(version, NewNonce(random));
        Validate(ack);
        return new Envelope(EnvelopeKind.HelloAck, id, Body: ToBody(ack, IpcJsonContext.Default.HelloAck));
    }

    /// <summary>Reads and validates the body of a hello envelope.</summary>
    /// <exception cref="FrameProtocolException">The envelope is not a well-formed hello.</exception>
    public static Hello ReadHello(Envelope envelope)
    {
        Hello hello = ReadBody(envelope, EnvelopeKind.Hello, IpcJsonContext.Default.Hello);
        Validate(hello);
        return hello;
    }

    /// <summary>Reads and validates the body of a hello_ack envelope.</summary>
    /// <exception cref="FrameProtocolException">The envelope is not a well-formed hello_ack.</exception>
    public static HelloAck ReadHelloAck(Envelope envelope)
    {
        HelloAck ack = ReadBody(envelope, EnvelopeKind.HelloAck, IpcJsonContext.Default.HelloAck);
        Validate(ack);
        return ack;
    }

    /// <summary>Returns the highest version both sides support, or null when there is none.</summary>
    public static int? NegotiateVersion(IReadOnlyList<int> offered)
    {
        int? best = null;
        foreach (int version in offered)
        {
            if (IpcProtocol.SupportedVersions.Contains(version) && (best is null || version > best))
            {
                best = version;
            }
        }

        return best;
    }

    private static string NewNonce(IRandomSource random)
    {
        Span<byte> nonce = stackalloc byte[IpcProtocol.NonceByteLength];
        random.Fill(nonce);
        return Convert.ToBase64String(nonce);
    }

    private static JsonElement ToBody<T>(T value, JsonTypeInfo<T> typeInfo) =>
        JsonSerializer.SerializeToElement(value, typeInfo);

    private static T ReadBody<T>(Envelope envelope, EnvelopeKind expected, JsonTypeInfo<T> typeInfo)
        where T : class
    {
        if (envelope.Kind != expected || envelope.Body is not { } body)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, $"Expected a '{EnvelopeCodec.NameOf(expected)}' envelope with a body.");
        }

        try
        {
            return body.Deserialize(typeInfo)
                ?? throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The handshake body is null.");
        }
        catch (JsonException error)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The handshake body does not match its schema.", error);
        }
    }

    private static void Validate(Hello hello)
    {
        bool versionsOk = hello.Versions.Count is >= 1 and <= MaxVersionsOffered && hello.Versions.All(static v => v >= 1);
        if (!string.Equals(hello.Protocol, IpcProtocol.Name, StringComparison.Ordinal)
            || !versionsOk
            || !IsToken(hello.Role, lowercaseOnly: true)
            || !IsToken(hello.BuildId, lowercaseOnly: false)
            || !IsNonce(hello.Nonce))
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The hello is not well-formed.");
        }
    }

    private static void Validate(HelloAck ack)
    {
        if (ack.Version < 1 || !IsNonce(ack.SessionNonce))
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The hello_ack is not well-formed.");
        }
    }

    private static bool IsNonce(string text)
    {
        Span<byte> bytes = stackalloc byte[IpcProtocol.NonceByteLength];
        return text.Length == 44 && Convert.TryFromBase64String(text, bytes, out int written) && written == IpcProtocol.NonceByteLength;
    }

    /// <summary>A short identifier: letters, digits and <c>. _ + -</c>, starting with a letter or digit.</summary>
    private static bool IsToken(string text, bool lowercaseOnly)
    {
        if (text.Length is 0 or > MaxTokenLength || !char.IsAsciiLetterOrDigit(text[0]))
        {
            return false;
        }

        foreach (char c in text)
        {
            bool allowed = char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '+' or '-';
            if (!allowed || (lowercaseOnly && char.IsAsciiLetterUpper(c)))
            {
                return false;
            }
        }

        return true;
    }
}
