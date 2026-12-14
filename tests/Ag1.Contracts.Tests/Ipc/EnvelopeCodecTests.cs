using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Testing;

namespace Ag1.Contracts.Tests.Ipc;

public sealed class EnvelopeCodecTests
{
    private const string ZeroNonce = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    public static TheoryData<EnvelopeKind> Kinds => [.. Enum.GetValues<EnvelopeKind>()];

    [Fact]
    public void There_are_seven_kinds_with_the_wire_names_of_the_plan()
    {
        string[] expected = ["hello", "hello_ack", "request", "response", "event", "cancel", "error"];

        Assert.Equal(expected, Enum.GetValues<EnvelopeKind>().Select(EnvelopeCodec.NameOf), StringComparer.Ordinal);
        Assert.Throws<ArgumentOutOfRangeException>(static () => EnvelopeCodec.NameOf((EnvelopeKind)99));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_kind_round_trips_through_a_frame(EnvelopeKind kind)
    {
        using JsonDocument body = JsonDocument.Parse("{\"n\":1,\"text\":\"é\"}");
        var envelope = new Envelope(kind, 18_446_744_073_709_551_615UL, "tool.execute", body.RootElement.Clone());

        Envelope decoded = EnvelopeCodec.DecodeFrame(EnvelopeCodec.EncodeFrame(envelope));

        Assert.Equal(kind, decoded.Kind);
        Assert.Equal(envelope.Id, decoded.Id);
        Assert.Equal("tool.execute", decoded.Method);
        Assert.Equal(1, decoded.Body!.Value.GetProperty("n").GetInt32());
        Assert.Equal("é", decoded.Body!.Value.GetProperty("text").GetString());
    }

    [Fact]
    public void The_wire_form_is_the_documented_object()
    {
        string request = Encoding.UTF8.GetString(EnvelopeCodec.Encode(new Envelope(EnvelopeKind.Request, 7, "ping")));
        string cancel = Encoding.UTF8.GetString(EnvelopeCodec.Encode(new Envelope(EnvelopeKind.Cancel, 0)));

        Assert.Equal("{\"v\":1,\"kind\":\"request\",\"id\":\"7\",\"method\":\"ping\"}", request);
        Assert.Equal("{\"v\":1,\"kind\":\"cancel\",\"id\":\"0\"}", cancel);
    }

    [Fact]
    public void An_unknown_kind_carries_the_code_the_plan_fixes()
    {
        FrameProtocolException received = Assert.Throws<FrameProtocolException>(static () =>
            EnvelopeCodec.Decode("{\"v\":1,\"kind\":\"subscribe\",\"id\":\"1\"}"u8));
        FrameProtocolException sent = Assert.Throws<FrameProtocolException>(static () =>
            EnvelopeCodec.Encode(new Envelope((EnvelopeKind)99, 1)));

        Assert.Equal("AG1-IPC-002", received.Code.Value);
        Assert.Equal(ErrorCodes.UnknownKindOrMethod, received.Code);
        Assert.Equal(ErrorCodes.UnknownKindOrMethod, sent.Code);
    }

    [Theory]
    [InlineData("{\"v\":2,\"kind\":\"cancel\",\"id\":\"1\"}")]
    [InlineData("{\"v\":1,\"kind\":\"cancel\",\"id\":\"01\"}")]
    [InlineData("{\"v\":1,\"kind\":\"request\",\"id\":\"1\"}")]
    [InlineData("{\"v\":1,\"kind\":\"request\",\"id\":\"1\",\"method\":\"Bad\"}")]
    [InlineData("{\"v\":1,\"kind\":\"response\",\"id\":\"1\",\"body\":[]}")]
    [InlineData("{\"v\":1,\"kind\":\"error\",\"id\":\"1\"}")]
    [InlineData("{\"v\":1,\"kind\":\"cancel\",\"id\":\"1\",\"extra\":1}")]
    [InlineData("not json")]
    public void Other_violations_carry_the_envelope_code(string json)
    {
        FrameProtocolException error = Assert.Throws<FrameProtocolException>(() => EnvelopeCodec.Decode(Encoding.UTF8.GetBytes(json)));

        Assert.Equal(ErrorCodes.EnvelopeInvalid, error.Code);
        Assert.Equal("AG1-IPC-003", error.Code.Value);
    }

    [Fact]
    public void An_envelope_that_would_be_rejected_on_receipt_cannot_be_sent()
    {
        using JsonDocument array = JsonDocument.Parse("[1]");
        JsonElement notAnObject = array.RootElement.Clone();

        Assert.Throws<FrameProtocolException>(static () => EnvelopeCodec.Encode(new Envelope(EnvelopeKind.Request, 1)));
        Assert.Throws<FrameProtocolException>(static () => EnvelopeCodec.Encode(new Envelope(EnvelopeKind.Request, 1, "a..b")));
        Assert.Throws<FrameProtocolException>(static () => EnvelopeCodec.Encode(new Envelope(EnvelopeKind.Hello, 1)));
        Assert.Throws<FrameProtocolException>(() => EnvelopeCodec.Encode(new Envelope(EnvelopeKind.Response, 1, Body: notAnObject)));
    }

    [Fact]
    public void Hello_round_trips_and_is_validated()
    {
        var random = new SeededRandomSource(1);
        Envelope envelope = Handshake.CreateHello(1, IpcProtocol.OwnerRole, "0.1.0+abc", random);

        Hello hello = Handshake.ReadHello(EnvelopeCodec.DecodeFrame(EnvelopeCodec.EncodeFrame(envelope)));

        Assert.Equal("ag1s-ipc", hello.Protocol);
        Assert.Equal([1], hello.Versions);
        Assert.Equal("owner", hello.Role);
        Assert.Equal("0.1.0+abc", hello.BuildId);
        Assert.Equal(32, Convert.FromBase64String(hello.Nonce).Length);
        Assert.NotEqual(hello.Nonce, Handshake.ReadHello(Handshake.CreateHello(2, IpcProtocol.AutomationRole, "b", random)).Nonce, StringComparer.Ordinal);
    }

    [Fact]
    public void Hello_ack_round_trips_and_is_validated()
    {
        Envelope envelope = Handshake.CreateHelloAck(1, 1, new SeededRandomSource(2));

        HelloAck ack = Handshake.ReadHelloAck(EnvelopeCodec.DecodeFrame(EnvelopeCodec.EncodeFrame(envelope)));

        Assert.Equal(1, ack.Version);
        Assert.Equal(32, Convert.FromBase64String(ack.SessionNonce).Length);
        Assert.Throws<FrameProtocolException>(static () => Handshake.CreateHelloAck(1, 0, new SeededRandomSource(2)));
    }

    [Theory]
    [InlineData("{\"protocol\":\"other\",\"versions\":[1],\"role\":\"owner\",\"buildId\":\"b\",\"nonce\":\"" + ZeroNonce + "\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[],\"role\":\"owner\",\"buildId\":\"b\",\"nonce\":\"" + ZeroNonce + "\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[0],\"role\":\"owner\",\"buildId\":\"b\",\"nonce\":\"" + ZeroNonce + "\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[1],\"role\":\"Owner\",\"buildId\":\"b\",\"nonce\":\"" + ZeroNonce + "\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[1],\"role\":\"owner\",\"buildId\":\"\",\"nonce\":\"" + ZeroNonce + "\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[1],\"role\":\"owner\",\"buildId\":\"b\",\"nonce\":\"AAAA\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[1],\"role\":\"owner\",\"buildId\":\"b\",\"nonce\":\"not base64 not base64 not base64 not base64!\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[1],\"role\":\"owner\",\"buildId\":\"b\"}")]
    [InlineData("{\"protocol\":\"ag1s-ipc\",\"versions\":[1],\"role\":\"owner\",\"buildId\":\"b\",\"nonce\":\"" + ZeroNonce + "\",\"admin\":true}")]
    public void A_malformed_hello_is_rejected(string body)
    {
        using JsonDocument document = JsonDocument.Parse(body);
        var envelope = new Envelope(EnvelopeKind.Hello, 1, Body: document.RootElement.Clone());

        FrameProtocolException error = Assert.Throws<FrameProtocolException>(() => Handshake.ReadHello(envelope));

        Assert.Equal(ErrorCodes.EnvelopeInvalid, error.Code);
    }

    [Fact]
    public void A_handshake_reader_refuses_the_wrong_kind()
    {
        Envelope ack = Handshake.CreateHelloAck(1, 1, new SeededRandomSource(3));
        Envelope hello = Handshake.CreateHello(1, "owner", "b", new SeededRandomSource(3));

        Assert.Throws<FrameProtocolException>(() => Handshake.ReadHello(ack));
        Assert.Throws<FrameProtocolException>(() => Handshake.ReadHelloAck(hello));
        Assert.Throws<FrameProtocolException>(static () => Handshake.ReadHello(new Envelope(EnvelopeKind.Hello, 1)));
    }

    [Fact]
    public void Version_negotiation_picks_the_highest_common_version_or_none()
    {
        Assert.Equal(1, Handshake.NegotiateVersion([1]));
        Assert.Equal(1, Handshake.NegotiateVersion([3, 1, 2]));
        Assert.Null(Handshake.NegotiateVersion([2, 3]));
        Assert.Null(Handshake.NegotiateVersion([]));
    }
}
