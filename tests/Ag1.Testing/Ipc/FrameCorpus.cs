using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Ag1.Testing.Ipc;

/// <summary>
/// The definition of the IPC frame corpus in <c>fixtures/ipc/frames</c>: valid frames of every kind, truncations,
/// header violations and malformed envelopes. Frames are assembled by hand here, never with the production codec,
/// so the corpus is an independent statement of the wire format (design spec §7.5).
/// </summary>
public static class FrameCorpus
{
    private const string Nonce = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    private const string Hello = "{\"protocol\":\"ag1s-ipc\",\"versions\":[1],\"role\":\"owner\",\"buildId\":\"0.1.0\",\"nonce\":\"" + Nonce + "\"}";
    private const string HelloAck = "{\"version\":1,\"sessionNonce\":\"" + Nonce + "\"}";
    private const string Cancel = "{\"v\":1,\"kind\":\"cancel\",\"id\":\"2\"}";
    private const string Request = "{\"v\":1,\"kind\":\"request\",\"id\":\"2\",\"method\":\"session.create\",\"body\":{\"workspace\":\"C:\\\\src\\\\app\"}}";

    private static readonly byte[] Magic = [0x41, 0x47, 0x31, 0x53];

    private static readonly (string Name, string Json)[] ValidEnvelopes =
    [
        ("hello-automation", "{\"v\":1,\"kind\":\"hello\",\"id\":\"1\",\"body\":{\"protocol\":\"ag1s-ipc\",\"versions\":[1,2],\"role\":\"automation\",\"buildId\":\"0.1.0+local\",\"nonce\":\"" + Nonce + "\"}}"),
        ("request-without-body", "{\"v\":1,\"kind\":\"request\",\"id\":\"3\",\"method\":\"ping\"}"),
        ("response-without-body", "{\"v\":1,\"kind\":\"response\",\"id\":\"3\"}"),
        ("response-with-method", "{\"v\":1,\"kind\":\"response\",\"id\":\"3\",\"method\":\"pong\"}"),
        ("event-without-method", "{\"v\":1,\"kind\":\"event\",\"id\":\"9\",\"body\":{}}"),
        ("members-in-another-order", "{\"id\":\"7\",\"kind\":\"cancel\",\"v\":1}"),
        ("body-before-kind", "{\"body\":{\"ok\":false},\"id\":\"7\",\"v\":1,\"kind\":\"response\"}"),
        ("insignificant-whitespace", "{ \"v\" : 1 ,\n\t\"kind\" : \"cancel\" ,\r\n \"id\" : \"7\" }"),
        ("null-method-and-body", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"7\",\"method\":null,\"body\":null}"),
        ("empty-body", "{\"v\":1,\"kind\":\"response\",\"id\":\"7\",\"body\":{}}"),
        ("method-single-letter", "{\"v\":1,\"kind\":\"request\",\"id\":\"7\",\"method\":\"a\"}"),
        ("method-with-digits-and-underscores", "{\"v\":1,\"kind\":\"request\",\"id\":\"7\",\"method\":\"tool_1.exec_2.x9\"}"),
        ("method-64-characters", "{\"v\":1,\"kind\":\"request\",\"id\":\"7\",\"method\":\"" + Repeat("a", 64) + "\"}"),
        ("body-with-escapes", "{\"v\":1,\"kind\":\"response\",\"id\":\"7\",\"body\":{\"text\":\"line\\nbreak \\u00e9 \\ud83d\\ude00 \\\"q\\\" \\\\ \\/\"}}"),
        ("body-with-literal-utf8", "{\"v\":1,\"kind\":\"response\",\"id\":\"7\",\"body\":{\"text\":\"\u00e9 \ud83d\ude00\"}}"),
        ("body-nested-to-depth-64", "{\"v\":1,\"kind\":\"response\",\"id\":\"7\",\"body\":" + Repeat("{\"a\":", 62) + "{}" + Repeat("}", 62) + "}"),
        ("body-with-many-value-types", "{\"v\":1,\"kind\":\"response\",\"id\":\"7\",\"body\":{\"n\":-1.5e3,\"b\":false,\"z\":null,\"a\":[1,[2,[3]]],\"s\":\"\"}}"),
        ("escaped-kind-and-names", "{\"\\u0076\":1,\"kind\":\"can\\u0063el\",\"id\":\"7\"}"),
    ];

    private static readonly (string Name, string Json)[] BadEnvelopes =
    [
        ("json-array", "[]"),
        ("json-string", "\"x\""),
        ("json-number", "1"),
        ("json-null", "null"),
        ("json-true", "true"),
        ("empty-object", "{}"),
        ("only-version", "{\"v\":1}"),
        ("missing-id", "{\"v\":1,\"kind\":\"cancel\"}"),
        ("missing-version", "{\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("missing-kind", "{\"v\":1,\"id\":\"1\"}"),
        ("version-2", "{\"v\":2,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("version-0", "{\"v\":0,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("version-negative", "{\"v\":-1,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("version-string", "{\"v\":\"1\",\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("version-fraction", "{\"v\":1.5,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("version-null", "{\"v\":null,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("version-too-large", "{\"v\":99999999999,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("kind-unknown", "{\"v\":1,\"kind\":\"nope\",\"id\":\"1\"}"),
        ("kind-wrong-case", "{\"v\":1,\"kind\":\"Cancel\",\"id\":\"1\"}"),
        ("kind-number", "{\"v\":1,\"kind\":7,\"id\":\"1\"}"),
        ("kind-null", "{\"v\":1,\"kind\":null,\"id\":\"1\"}"),
        ("kind-empty", "{\"v\":1,\"kind\":\"\",\"id\":\"1\"}"),
        ("kind-with-space", "{\"v\":1,\"kind\":\"cancel \",\"id\":\"1\"}"),
        ("kind-hello-ack-with-dash", "{\"v\":1,\"kind\":\"hello-ack\",\"id\":\"1\",\"body\":{}}"),
        ("id-number", "{\"v\":1,\"kind\":\"cancel\",\"id\":1}"),
        ("id-negative", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"-1\"}"),
        ("id-leading-zero", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"01\"}"),
        ("id-fraction", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"1.0\"}"),
        ("id-leading-space", "{\"v\":1,\"kind\":\"cancel\",\"id\":\" 1\"}"),
        ("id-trailing-space", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"1 \"}"),
        ("id-empty", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"\"}"),
        ("id-overflow", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"18446744073709551616\"}"),
        ("id-hex", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"0x10\"}"),
        ("id-plus", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"+1\"}"),
        ("id-null", "{\"v\":1,\"kind\":\"cancel\",\"id\":null}"),
        ("id-21-digits", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"100000000000000000000\"}"),
        ("id-arabic-indic-digit", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"\u0661\"}"),
        ("request-without-method", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\"}"),
        ("method-empty", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"\"}"),
        ("method-uppercase", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"Ping\"}"),
        ("method-double-dot", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"a..b\"}"),
        ("method-leading-dot", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\".a\"}"),
        ("method-trailing-dot", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"a.\"}"),
        ("method-with-space", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"a b\"}"),
        ("method-starts-with-digit", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"1a\"}"),
        ("method-65-characters", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"" + Repeat("a", 65) + "\"}"),
        ("method-number", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":5}"),
        ("method-with-slash", "{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"a/b\"}"),
        ("body-array", "{\"v\":1,\"kind\":\"response\",\"id\":\"1\",\"body\":[]}"),
        ("body-string", "{\"v\":1,\"kind\":\"response\",\"id\":\"1\",\"body\":\"x\"}"),
        ("body-number", "{\"v\":1,\"kind\":\"response\",\"id\":\"1\",\"body\":1}"),
        ("body-true", "{\"v\":1,\"kind\":\"response\",\"id\":\"1\",\"body\":true}"),
        ("hello-without-body", "{\"v\":1,\"kind\":\"hello\",\"id\":\"1\"}"),
        ("hello-ack-without-body", "{\"v\":1,\"kind\":\"hello_ack\",\"id\":\"1\"}"),
        ("error-without-body", "{\"v\":1,\"kind\":\"error\",\"id\":\"1\"}"),
        ("hello-null-body", "{\"v\":1,\"kind\":\"hello\",\"id\":\"1\",\"body\":null}"),
        ("unknown-member", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"1\",\"extra\":true}"),
        ("member-wrong-case", "{\"V\":1,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("duplicate-version", "{\"v\":1,\"v\":1,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("duplicate-kind", "{\"v\":1,\"kind\":\"cancel\",\"kind\":\"hello\",\"id\":\"1\"}"),
        ("duplicate-id", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"1\",\"id\":\"2\"}"),
        ("trailing-comma", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"1\",}"),
        ("single-quotes", "{'v':1,'kind':'cancel','id':'1'}"),
        ("comment", "{\"v\":1,/*c*/\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("unterminated-object", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"1\""),
        ("unterminated-string", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"1"),
        ("two-objects", Cancel + Cancel),
        ("garbage-after-object", Cancel + "x"),
        ("whitespace-only", "   "),
        ("open-brace-only", "{"),
        ("unquoted-name", "{v:1,\"kind\":\"cancel\",\"id\":\"1\"}"),
        ("body-nested-to-depth-65", "{\"v\":1,\"kind\":\"response\",\"id\":\"7\",\"body\":" + Repeat("{\"a\":", 63) + "{}" + Repeat("}", 63) + "}"),
        ("body-nested-very-deep", "{\"v\":1,\"kind\":\"response\",\"id\":\"7\",\"body\":" + Repeat("{\"a\":", 500) + "{}" + Repeat("}", 500) + "}"),
        ("lone-surrogate-in-kind", "{\"v\":1,\"kind\":\"\\ud800\",\"id\":\"1\"}"),
        ("lone-surrogate-in-id", "{\"v\":1,\"kind\":\"cancel\",\"id\":\"\\udc00\"}"),
        ("bad-escape", "{\"v\":1,\"kind\":\"can\\qcel\",\"id\":\"1\"}"),
        ("nul-after-object", Cancel + "\0"),
        ("raw-newline-in-string", "{\"v\":1,\"kind\":\"can\ncel\",\"id\":\"1\"}"),
    ];

    /// <summary>Every corpus entry, in file order.</summary>
    public static IReadOnlyList<FrameCorpusEntry> Build()
    {
        var entries = new List<FrameCorpusEntry>();
        AddValidKinds(entries);
        foreach ((string name, string json) in ValidEnvelopes)
        {
            Add(entries, valid: true, name, Frame(Utf8(json)));
        }

        AddTruncations(entries);
        AddHeaderViolations(entries);
        foreach ((string name, string json) in BadEnvelopes)
        {
            Add(entries, valid: false, name, Frame(Utf8(json)));
        }

        AddEncodingViolations(entries);
        return entries;
    }

    /// <summary>Writes the corpus to <paramref name="directory"/>, replacing every <c>.hex</c> file in it.</summary>
    public static void WriteTo(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (string stale in Directory.GetFiles(directory, "*.hex"))
        {
            File.Delete(stale);
        }

        foreach (FrameCorpusEntry entry in Build())
        {
            File.WriteAllText(Path.Combine(directory, entry.FileName), ToHexText(entry.Bytes.Span), new UTF8Encoding(false));
        }
    }

    /// <summary>Renders bytes as lowercase hex, 32 bytes per line.</summary>
    public static string ToHexText(ReadOnlySpan<byte> bytes)
    {
        string hex = Convert.ToHexStringLower(bytes);
        var text = new StringBuilder(hex.Length + (hex.Length / 64) + 1);
        for (int offset = 0; offset < hex.Length; offset += 64)
        {
            text.Append(hex, offset, Math.Min(64, hex.Length - offset)).Append('\n');
        }

        if (hex.Length == 0)
        {
            text.Append('\n');
        }

        return text.ToString();
    }

    /// <summary>Parses the text written by <see cref="ToHexText"/>.</summary>
    public static byte[] FromHexText(string text) =>
        Convert.FromHexString(text.Replace("\n", string.Empty, StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal));

    private static void AddValidKinds(List<FrameCorpusEntry> entries)
    {
        foreach (string id in new[] { "0", "1", "42", "18446744073709551615" })
        {
            string prefix = "{\"v\":1,\"id\":\"" + id + "\",\"kind\":";
            Add(entries, valid: true, "hello-id-" + id, Frame(Utf8(prefix + "\"hello\",\"body\":" + Hello + "}")));
            Add(entries, valid: true, "hello-ack-id-" + id, Frame(Utf8(prefix + "\"hello_ack\",\"body\":" + HelloAck + "}")));
            Add(entries, valid: true, "request-id-" + id, Frame(Utf8(prefix + "\"request\",\"method\":\"session.create\",\"body\":{\"workspace\":\"C:\\\\src\"}}")));
            Add(entries, valid: true, "response-id-" + id, Frame(Utf8(prefix + "\"response\",\"body\":{\"ok\":true}}")));
            Add(entries, valid: true, "event-id-" + id, Frame(Utf8(prefix + "\"event\",\"method\":\"tool.output\",\"body\":{\"seq\":1,\"chunkBase64\":\"aGk=\"}}")));
            Add(entries, valid: true, "cancel-id-" + id, Frame(Utf8(prefix + "\"cancel\"}")));
            Add(entries, valid: true, "error-id-" + id, Frame(Utf8(prefix + "\"error\",\"body\":{\"code\":\"AG1-IPC-002\",\"message\":\"unknown method\"}}")));
        }
    }

    private static void AddTruncations(List<FrameCorpusEntry> entries)
    {
        byte[] cancel = Frame(Utf8(Cancel));
        for (int length = 0; length < cancel.Length; length++)
        {
            Add(entries, valid: false, string.Create(CultureInfo.InvariantCulture, $"truncated-cancel-at-{length:D2}"), cancel[..length]);
        }

        byte[] request = Frame(Utf8(Request));
        for (int length = 1; length < request.Length; length += 3)
        {
            Add(entries, valid: false, string.Create(CultureInfo.InvariantCulture, $"truncated-request-at-{length:D3}"), request[..length]);
        }

        Add(entries, valid: false, "trailing-byte-after-frame", [.. cancel, 0x00]);
        Add(entries, valid: false, "two-frames-in-one-buffer", [.. cancel, .. cancel]);
    }

    private static void AddHeaderViolations(List<FrameCorpusEntry> entries)
    {
        byte[] payload = Utf8(Cancel);
        uint length = (uint)payload.Length;
        byte[][] magics =
        [
            [0x40, 0x47, 0x31, 0x53], [0x41, 0x46, 0x31, 0x53], [0x41, 0x47, 0x30, 0x53], [0x41, 0x47, 0x31, 0x54],
            [0x61, 0x67, 0x31, 0x73], [0x00, 0x00, 0x00, 0x00], [0x53, 0x31, 0x47, 0x41], [0x41, 0x47, 0x31, 0x20],
            [0x7B, 0x22, 0x76, 0x22], [0xFF, 0xFF, 0xFF, 0xFF],
        ];
        for (int i = 0; i < magics.Length; i++)
        {
            Add(entries, valid: false, string.Create(CultureInfo.InvariantCulture, $"magic-{i + 1:D2}"), [.. Header(magics[i], 1, 0, 0, 0, length), .. payload]);
        }

        foreach (byte version in new byte[] { 0, 2, 3, 0x7F, 0x80, 0xFF })
        {
            Add(entries, valid: false, string.Create(CultureInfo.InvariantCulture, $"version-{version}"), [.. Header(Magic, version, 0, 0, 0, length), .. payload]);
        }

        foreach (byte flags in new byte[] { 1, 2, 0x40, 0x80, 0xFF })
        {
            Add(entries, valid: false, string.Create(CultureInfo.InvariantCulture, $"flags-{flags}"), [.. Header(Magic, 1, flags, 0, 0, length), .. payload]);
        }

        foreach ((byte first, byte second) in new (byte, byte)[] { (1, 0), (0xFF, 0), (0, 1), (0, 0xFF), (0xFF, 0xFF) })
        {
            Add(entries, valid: false, string.Create(CultureInfo.InvariantCulture, $"reserved-{first}-{second}"), [.. Header(Magic, 1, 0, first, second, length), .. payload]);
        }

        Add(entries, valid: false, "length-zero-header-only", Header(Magic, 1, 0, 0, 0, 0));
        Add(entries, valid: false, "length-zero-with-payload", [.. Header(Magic, 1, 0, 0, 0, 0), .. payload]);
        Add(entries, valid: false, "length-16mib-plus-1", Header(Magic, 1, 0, 0, 0, 16_777_217));
        Add(entries, valid: false, "length-16mib-plus-1-with-bytes", [.. Header(Magic, 1, 0, 0, 0, 16_777_217), .. payload]);
        Add(entries, valid: false, "length-max-uint32", Header(Magic, 1, 0, 0, 0, uint.MaxValue));
        Add(entries, valid: false, "length-sign-bit", Header(Magic, 1, 0, 0, 0, 0x8000_0000));
        Add(entries, valid: false, "length-big-endian", [.. Magic, 1, 0, 0, 0, 0, 0, 0, (byte)length, .. payload]);
        Add(entries, valid: false, "length-one-more-than-payload", [.. Header(Magic, 1, 0, 0, 0, length + 1), .. payload]);
        Add(entries, valid: false, "length-one-less-than-payload", [.. Header(Magic, 1, 0, 0, 0, length - 1), .. payload]);
        Add(entries, valid: false, "length-16mib-exact-but-truncated", [.. Header(Magic, 1, 0, 0, 0, 16_777_216), .. payload]);
    }

    private static void AddEncodingViolations(List<FrameCorpusEntry> entries)
    {
        byte[] cancel = Utf8(Cancel);
        Add(entries, valid: false, "byte-order-mark", Frame([0xEF, 0xBB, 0xBF, .. cancel]));
        Add(entries, valid: false, "invalid-utf8-in-method", Frame([.. Utf8("{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\""), 0xFF, 0xFE, .. Utf8("\"}")]));
        Add(entries, valid: false, "overlong-utf8-in-kind", Frame([.. Utf8("{\"v\":1,\"kind\":\""), 0xC0, 0xAF, .. Utf8("\",\"id\":\"1\"}")]));
        Add(entries, valid: false, "nul-byte-payload", Frame([0x00]));
        Add(entries, valid: false, "utf16-encoded-payload", Frame(Encoding.Unicode.GetBytes(Cancel)));
    }

    private static void Add(List<FrameCorpusEntry> entries, bool valid, string name, byte[] bytes) =>
        entries.Add(new FrameCorpusEntry(entries.Count + 1, valid, name, bytes));

    private static byte[] Frame(byte[] payload) => [.. Header(Magic, 1, 0, 0, 0, (uint)payload.Length), .. payload];

    private static byte[] Header(byte[] magic, byte version, byte flags, byte reservedFirst, byte reservedSecond, uint length)
    {
        byte[] header = new byte[12];
        magic.CopyTo(header, 0);
        header[4] = version;
        header[5] = flags;
        header[6] = reservedFirst;
        header[7] = reservedSecond;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(8), length);
        return header;
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));
}
