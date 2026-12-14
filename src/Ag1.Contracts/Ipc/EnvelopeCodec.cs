using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using Ag1.Contracts.Json;
using Ag1.Domain.Errors;

namespace Ag1.Contracts.Ipc;

/// <summary>
/// Encodes and strictly decodes the JSON envelope carried in a frame. Every violation is a
/// <see cref="FrameProtocolException"/>; an unknown kind carries the code <c>AG1-IPC-002</c>.
/// </summary>
public static class EnvelopeCodec
{
    private const int MaxMethodLength = 64;

    private static readonly FrozenDictionary<string, EnvelopeKind> KindsByName = new Dictionary<string, EnvelopeKind>(StringComparer.Ordinal)
    {
        ["hello"] = EnvelopeKind.Hello,
        ["hello_ack"] = EnvelopeKind.HelloAck,
        ["request"] = EnvelopeKind.Request,
        ["response"] = EnvelopeKind.Response,
        ["event"] = EnvelopeKind.Event,
        ["cancel"] = EnvelopeKind.Cancel,
        ["error"] = EnvelopeKind.Error,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenDictionary<EnvelopeKind, string> NamesByKind =
        KindsByName.ToFrozenDictionary(static pair => pair.Value, static pair => pair.Key);

    /// <summary>The wire name of <paramref name="kind"/>.</summary>
    public static string NameOf(EnvelopeKind kind) =>
        NamesByKind.TryGetValue(kind, out string? name)
            ? name
            : throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not an envelope kind.");

    /// <summary>Returns the frame payload for <paramref name="envelope"/>.</summary>
    /// <exception cref="FrameProtocolException">The envelope breaks one of the rules it would be rejected for on receipt.</exception>
    public static byte[] Encode(Envelope envelope)
    {
        Validate(envelope);
        var wire = new EnvelopeWire(
            IpcProtocol.Version,
            NameOf(envelope.Kind),
            envelope.Id.ToString(CultureInfo.InvariantCulture),
            envelope.Method,
            envelope.Body);
        return JsonSerializer.SerializeToUtf8Bytes(wire, IpcJsonContext.Default.EnvelopeWire);
    }

    /// <summary>Returns a complete frame (header and payload) for <paramref name="envelope"/>.</summary>
    public static byte[] EncodeFrame(Envelope envelope) => FrameCodec.Encode(Encode(envelope));

    /// <summary>Decodes a buffer that must hold exactly one frame.</summary>
    /// <exception cref="FrameProtocolException">The frame or its envelope breaks a rule.</exception>
    public static Envelope DecodeFrame(ReadOnlySpan<byte> frame) => Decode(FrameCodec.DecodeSingle(frame));

    /// <summary>Decodes and validates a frame payload.</summary>
    /// <exception cref="FrameProtocolException">The payload is not a well-formed envelope.</exception>
    public static Envelope Decode(ReadOnlySpan<byte> payload)
    {
        EnvelopeWire wire;
        try
        {
            wire = JsonSerializer.Deserialize(payload, IpcJsonContext.Default.EnvelopeWire)
                ?? throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The envelope is null.");
        }
        catch (JsonException error)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "The frame payload is not a well-formed envelope.", error);
        }

        if (wire.V != IpcProtocol.Version)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, $"Envelope version {wire.V} is not supported.");
        }

        if (!KindsByName.TryGetValue(wire.Kind, out EnvelopeKind kind))
        {
            throw new FrameProtocolException(ErrorCodes.UnknownKindOrMethod, "The envelope kind is not known.");
        }

        var envelope = new Envelope(kind, ParseId(wire.Id), wire.Method, wire.Body);
        Validate(envelope);
        return envelope;
    }

    private static void Validate(Envelope envelope)
    {
        if (!NamesByKind.ContainsKey(envelope.Kind))
        {
            throw new FrameProtocolException(ErrorCodes.UnknownKindOrMethod, "The envelope kind is not known.");
        }

        if (envelope.Method is { } method && !IsMethodName(method))
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "A method name is dot-separated lowercase words of at most 64 characters.");
        }

        if (envelope.Kind == EnvelopeKind.Request && envelope.Method is null)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "A request must name a method.");
        }

        if (envelope.Body is { ValueKind: not JsonValueKind.Object })
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "An envelope body must be a JSON object.");
        }

        if (envelope.Body is null && envelope.Kind is EnvelopeKind.Hello or EnvelopeKind.HelloAck or EnvelopeKind.Error)
        {
            throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, $"A '{NameOf(envelope.Kind)}' envelope must have a body.");
        }
    }

    /// <summary>An id is a decimal uint64 in its shortest form: no sign, no leading zeros, no spaces.</summary>
    private static ulong ParseId(string text)
    {
        bool shortest = text.Length is >= 1 and <= 20 && (text.Length == 1 || text[0] != '0');
        foreach (char c in text)
        {
            shortest &= c is >= '0' and <= '9';
        }

        return shortest && ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id)
            ? id
            : throw new FrameProtocolException(ErrorCodes.EnvelopeInvalid, "An envelope id is a decimal unsigned 64-bit integer.");
    }

    private static bool IsMethodName(string method)
    {
        if (method.Length is 0 or > MaxMethodLength)
        {
            return false;
        }

        bool wordStart = true;
        foreach (char c in method)
        {
            if (wordStart)
            {
                if (c is < 'a' or > 'z')
                {
                    return false;
                }

                wordStart = false;
            }
            else if (c == '.')
            {
                wordStart = true;
            }
            else if (c is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
            {
                return false;
            }
        }

        return !wordStart;
    }
}
