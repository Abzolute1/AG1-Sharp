using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;
using Ag1.Journal.Tests.Support;

namespace Ag1.Journal.Tests.Cache;

/// <summary>
/// The projection's check of the cached input of an answer (P5.4 contract 13; plan revision 65,
/// design notes C5): absent, or 1 to the input tokens.
/// </summary>
public sealed class CachedInputProjectionTests : OpenJournalTest
{
    private static readonly Sha256Digest Prompt = Sha256Digest.Compute("prompt"u8);
    private static readonly Sha256Digest Surface = Sha256Digest.Compute("tool surface"u8);
    private static readonly Sha256Digest Request = Sha256Digest.Compute("request"u8);
    private static readonly Sha256Digest Answer = Sha256Digest.Compute("response"u8);
    private static readonly ContextStats Stats = new(Messages: 1, HeadBytes: 900, HistoryBytes: 40, TailBytes: 12, EstimatedTokens: 240);

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(99)]
    [InlineData(100)]
    public async Task An_answer_s_cached_input_is_absent_or_a_part_of_its_input(int? cached)
    {
        TurnId turn = await SentAsync();

        await Session.AppendAsync(new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.EndTurn, cached));

        JournalAssert.Valid(Journal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(101)]
    public async Task Any_other_cached_input_is_refused(int cached)
    {
        TurnId turn = await SentAsync();

        await RejectedAsync(ErrorCodes.PayloadInvalid, new TurnModelResponded(turn, 1, Answer, 400, 100, 20, StopReason.EndTurn, cached));
    }

    private async Task<TurnId> SentAsync()
    {
        TurnId turn = TurnId.New(Journal.Ids);
        await Session.AppendAsync(new TurnStarted(turn, Prompt, 6, Surface, Session.Policy));
        await Session.AppendAsync(new ContextCompiled(turn, 1, Request, Stats), new TurnModelRequested(turn, 1, Request));
        return turn;
    }
}
