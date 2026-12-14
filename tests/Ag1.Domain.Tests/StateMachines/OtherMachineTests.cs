using Ag1.Domain.StateMachines;

namespace Ag1.Domain.Tests.StateMachines;

public sealed class OtherMachineTests
{
    private static readonly Dictionary<(ApprovalState, ApprovalTrigger), ApprovalState> LegalApproval = new()
    {
        [(ApprovalState.Requested, ApprovalTrigger.Grant)] = ApprovalState.Granted,
        [(ApprovalState.Requested, ApprovalTrigger.Deny)] = ApprovalState.Denied,
        [(ApprovalState.Requested, ApprovalTrigger.Expire)] = ApprovalState.Expired,
        [(ApprovalState.Requested, ApprovalTrigger.Void)] = ApprovalState.Voided,
        [(ApprovalState.Granted, ApprovalTrigger.Consume)] = ApprovalState.Consumed,
        [(ApprovalState.Granted, ApprovalTrigger.Expire)] = ApprovalState.Expired,
        [(ApprovalState.Granted, ApprovalTrigger.Void)] = ApprovalState.Voided,
    };

    private static readonly Dictionary<(SessionState, SessionTrigger), SessionState> LegalSession = new()
    {
        [(SessionState.Active, SessionTrigger.Suspend)] = SessionState.Suspended,
        [(SessionState.Active, SessionTrigger.Close)] = SessionState.Closed,
        [(SessionState.Suspended, SessionTrigger.Resume)] = SessionState.Active,
        [(SessionState.Suspended, SessionTrigger.Close)] = SessionState.Closed,
    };

    private static readonly Dictionary<(EpochState, EpochTrigger), EpochState> LegalEpoch = new()
    {
        [(EpochState.Open, EpochTrigger.Close)] = EpochState.Closed,
        [(EpochState.Open, EpochTrigger.Fence)] = EpochState.Fenced,
    };

    [Fact]
    public void Approval_pairs_behave_as_specified() =>
        Assert.Equal(30, CheckAllPairs(LegalApproval, ApprovalMachine.Next));

    [Fact]
    public void Session_pairs_behave_as_specified() =>
        Assert.Equal(9, CheckAllPairs(LegalSession, SessionMachine.Next));

    [Fact]
    public void Epoch_pairs_behave_as_specified() =>
        Assert.Equal(6, CheckAllPairs(LegalEpoch, EpochMachine.Next));

    [Fact]
    public void Approval_terminal_states_are_denied_expired_voided_and_consumed()
    {
        Assert.Equal(
            [ApprovalState.Denied, ApprovalState.Expired, ApprovalState.Voided, ApprovalState.Consumed],
            Enum.GetValues<ApprovalState>().Where(ApprovalMachine.IsTerminal));
        Assert.All(
            Enum.GetValues<ApprovalState>().Where(ApprovalMachine.IsTerminal),
            static state => Assert.All(Enum.GetValues<ApprovalTrigger>(), trigger => Assert.False(ApprovalMachine.Next(state, trigger).IsLegal)));
    }

    [Fact]
    public void Approval_timers_are_ten_minutes_and_thirty_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(600), ApprovalMachine.RequestTimeToLive);
        Assert.Equal(TimeSpan.FromSeconds(30), ApprovalMachine.GrantTimeToLive);
    }

    [Fact]
    public void Initial_states_are_the_zero_values()
    {
        Assert.Equal(OperationState.Proposed, default(OperationState));
        Assert.Equal(ApprovalState.Requested, default(ApprovalState));
        Assert.Equal(SessionState.Active, default(SessionState));
        Assert.Equal(EpochState.Open, default(EpochState));
        Assert.Equal(EffectCertainty.None, default(EffectCertainty));
    }

    [Fact]
    public void Void_and_suspend_reasons_are_the_ones_the_plan_names()
    {
        Assert.Equal(
            ["EpochFenced", "WorkspaceMutated", "PolicyChanged", "OperationCancelled", "SessionClosed"],
            Enum.GetNames<VoidReason>());
        Assert.Equal(["EpochFenced", "Bug", "Integrity"], Enum.GetNames<SuspendReason>());
        Assert.Equal(["Policy", "Approval"], Enum.GetNames<AuthorizationBasis>());
        Assert.Equal(["None", "Committed", "Unknown"], Enum.GetNames<EffectCertainty>());
    }

    private static int CheckAllPairs<TState, TTrigger>(
        Dictionary<(TState, TTrigger), TState> legal,
        Func<TState, TTrigger, Transition<TState>> next)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        int checkedPairs = 0;
        foreach (TState state in Enum.GetValues<TState>())
        {
            foreach (TTrigger trigger in Enum.GetValues<TTrigger>())
            {
                Transition<TState> transition = next(state, trigger);
                if (legal.TryGetValue((state, trigger), out TState expected))
                {
                    Assert.True(transition.IsLegal, $"{state} + {trigger} should be legal");
                    Assert.Equal(expected, transition.State);
                }
                else
                {
                    Assert.False(transition.IsLegal, $"{state} + {trigger} should be illegal");
                }

                checkedPairs++;
            }
        }

        return checkedPairs;
    }
}
