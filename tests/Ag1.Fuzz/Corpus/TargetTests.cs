using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Providers.Sse;
using Ag1.Testing;

namespace Ag1.Fuzz.Corpus;

/// <summary>
/// The targets and the bounded run themselves (plan revision 67, design notes C2 and C5):
/// a well-formed input returns; each declared exception is told apart from any other; a broken property and a target that
/// does not end are findings. This shows that the replay can fail.
/// </summary>
public sealed class TargetTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> WellFormed => new()
    {
        { "sse", "anthropic/text-simple.sse" },
        { "anthropic", "anthropic/text-simple.sse" },
        { "openai", "openai/text-simple.sse" },
    };

    [Theory]
    [MemberData(nameof(WellFormed))]
    public async Task A_well_formed_fixture_returns(string target, string fixture)
    {
        byte[] bytes = await File.ReadAllBytesAsync(RepositoryPaths.Fixture("providers", fixture), Ct);

        Assert.Equal((SeedEnd.Returned, (Exception?)null), await SeedRun.RunAsync(Targets.Named(target), bytes, Ct));
    }

    [Fact]
    public async Task An_event_over_the_decoder_s_limit_is_the_sse_target_s_declared_exception_and_each_mapper_s_failure()
    {
        // Too large to commit as a seed (C3), so made here.
        byte[] oversized = [.. "data: "u8, .. Enumerable.Repeat((byte)'a', SseDecoder.MaxEventBytes + 1), .. "\n\n"u8];

        (SeedEnd end, Exception? error) = await SeedRun.RunAsync(Targets.Named("sse"), oversized, Ct);

        Assert.Equal(SeedEnd.Declared, end);
        Assert.IsType<SseProtocolException>(error);
        Assert.Equal(SeedEnd.Returned, (await SeedRun.RunAsync(Targets.Named("anthropic"), oversized, Ct)).End);
        Assert.Equal(SeedEnd.Returned, (await SeedRun.RunAsync(Targets.Named("openai"), oversized, Ct)).End);
    }

    [Fact]
    public async Task A_frame_and_a_JSON_value_return_and_their_malformed_forms_throw_what_their_targets_declare()
    {
        byte[] frame = EnvelopeCodec.EncodeFrame(new Envelope(EnvelopeKind.Cancel, 2, Method: null, Body: null));

        Assert.Equal(SeedEnd.Returned, (await SeedRun.RunAsync(Targets.Named("frames"), frame, Ct)).End);
        Assert.Equal(SeedEnd.Declared, (await SeedRun.RunAsync(Targets.Named("frames"), frame.AsMemory(0, frame.Length - 1), Ct)).End);
        Assert.Equal(SeedEnd.Returned, (await SeedRun.RunAsync(Targets.Named("canonical-json"), "{\"b\":1,\"a\":[true]}"u8.ToArray(), Ct)).End);
        Assert.Equal(SeedEnd.Declared, (await SeedRun.RunAsync(Targets.Named("canonical-json"), "{\"a\":"u8.ToArray(), Ct)).End);
    }

    [Fact]
    public async Task An_exception_a_target_does_not_declare_is_a_finding_even_of_the_kind_another_declares()
    {
        var frames = Targets.Named("frames");
        var throwsOther = frames with { Run = static _ => throw new InvalidOperationException("a bug") };
        var throwsJson = frames with { Run = static _ => throw new Ag1.Domain.Canonical.CanonicalJsonException(Ag1.Domain.Canonical.CanonicalJsonRejection.DuplicateMember) };
        var mapper = Targets.Named("anthropic") with { Run = static _ => throw new SseProtocolException("too long") };

        Assert.Equal(SeedEnd.Undeclared, (await SeedRun.RunAsync(throwsOther, ReadOnlyMemory<byte>.Empty, Ct)).End);
        Assert.Equal(SeedEnd.Undeclared, (await SeedRun.RunAsync(throwsJson, ReadOnlyMemory<byte>.Empty, Ct)).End);
        Assert.Equal(SeedEnd.Undeclared, (await SeedRun.RunAsync(mapper, ReadOnlyMemory<byte>.Empty, Ct)).End);
    }

    [Fact]
    public async Task A_property_that_does_not_hold_is_a_finding()
    {
        var broken = Targets.Named("canonical-json") with { Run = static _ => throw new FuzzFindingException("canonicalizing twice changes the bytes") };

        (SeedEnd end, Exception? error) = await SeedRun.RunAsync(broken, Encoding.UTF8.GetBytes("{}"), Ct);

        Assert.Equal(SeedEnd.Undeclared, end);
        Assert.IsType<FuzzFindingException>(error);
    }

    [Fact]
    public async Task A_target_that_does_not_end_within_a_second_has_hung()
    {
        var never = new TaskCompletionSource();
        var hanging = Targets.Named("frames") with { Run = _ => never.Task };

        long started = TimeProvider.System.GetTimestamp();
        (SeedEnd end, _) = await SeedRun.RunAsync(hanging, ReadOnlyMemory<byte>.Empty, Ct);

        Assert.Equal(TimeSpan.FromSeconds(1), SeedRun.Limit);
        Assert.Equal(SeedEnd.Hung, end);

        // The runtime's timers count in the system tick of about 15.6 ms, so the limit can end that much before the
        // high-resolution clock reaches it.
        Assert.True(TimeProvider.System.GetElapsedTime(started) >= SeedRun.Limit - TimeSpan.FromMilliseconds(16));
        never.SetResult();
    }

    [Fact]
    public async Task A_target_that_blocks_its_thread_is_bounded_too()
    {
        using var released = new ManualResetEventSlim();
        var blocking = Targets.Named("frames") with
        {
            Run = _ =>
            {
                // Bounded, so that a run that waits for the target ends in 10 s rather than never.
                released.Wait(TimeSpan.FromSeconds(10));
                return Task.CompletedTask;
            },
        };

        long started = TimeProvider.System.GetTimestamp();
        (SeedEnd end, _) = await SeedRun.RunAsync(blocking, ReadOnlyMemory<byte>.Empty, Ct);
        TimeSpan took = TimeProvider.System.GetElapsedTime(started);
        released.Set();

        Assert.Equal(SeedEnd.Hung, end);
        Assert.True(took < TimeSpan.FromSeconds(10), $"{took}");
    }
}
