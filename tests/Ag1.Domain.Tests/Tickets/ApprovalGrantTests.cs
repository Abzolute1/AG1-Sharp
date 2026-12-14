using Ag1.Domain.Authority;
using Ag1.Domain.Errors;
using Ag1.Domain.Ids;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tests.Tickets;

public sealed class ApprovalGrantTests
{
    [Fact]
    public async Task Sixty_four_threads_racing_consume_yield_exactly_one_success()
    {
        for (int round = 0; round < 100; round++)
        {
            var race = new ConsumeRace(AuthorityFixture.NewGrant());

            await race.RunAsync(threads: 64);

            Assert.Equal(1, race.Successes);
            Assert.Equal(63, race.AlreadyConsumed);
        }
    }

    [Fact]
    public void A_valid_grant_is_consumed_once()
    {
        var custody = new Custody<ApprovalGrant>(AuthorityFixture.NewGrant());
        Assert.False(custody.Held.IsConsumed);

        custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.Binding, AuthorityFixture.Expires.AddTicks(-1));

        Assert.True(custody.Held.IsConsumed);
    }

    [Fact]
    public void A_second_consume_fails_with_already_consumed()
    {
        AuthorityException error = Assert.Throws<AuthorityException>(static () =>
        {
            var custody = new Custody<ApprovalGrant>(AuthorityFixture.NewGrant());
            custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.Binding, AuthorityFixture.Issued);
            custody.Held.Consume(AuthorityFixture.Epoch, AuthorityFixture.Binding, AuthorityFixture.Issued);
        });

        Assert.Equal(ErrorCodes.ApprovalAlreadyConsumed, error.Code);
    }

    [Fact]
    public void An_expired_grant_fails_with_approval_expired()
    {
        AuthorityException error = Assert.Throws<AuthorityException>(static () =>
            AuthorityFixture.NewGrant().Consume(AuthorityFixture.Epoch, AuthorityFixture.Binding, AuthorityFixture.Expires));

        Assert.Equal(ErrorCodes.ApprovalExpired, error.Code);
        Assert.Equal(ErrorClass.Policy, error.Class);
    }

    [Fact]
    public void A_grant_from_an_older_epoch_fails_with_approval_fenced()
    {
        AuthorityException error = Assert.Throws<AuthorityException>(static () =>
            AuthorityFixture.NewGrant().Consume(AuthorityFixture.Epoch.Next(), AuthorityFixture.Binding, AuthorityFixture.Issued));

        Assert.Equal(ErrorCodes.ApprovalFenced, error.Code);
        Assert.Equal(ErrorClass.Fenced, error.Class);
    }

    [Fact]
    public void A_different_action_fails_with_digest_mismatch()
    {
        ApprovalBinding other = AuthorityFixture.Binding with { ActionDigest = AuthorityFixture.OtherAction };

        AuthorityException error = Assert.Throws<AuthorityException>(() =>
            AuthorityFixture.NewGrant().Consume(AuthorityFixture.Epoch, other, AuthorityFixture.Issued));

        Assert.Equal(ErrorCodes.ApprovalDigestMismatch, error.Code);
    }

    [Fact]
    public void A_workspace_mutation_after_the_request_makes_the_grant_stale()
    {
        ApprovalBinding mutated = AuthorityFixture.Binding with { WorkspaceMutationSeq = AuthorityFixture.Binding.WorkspaceMutationSeq + 1 };

        AuthorityException error = Assert.Throws<AuthorityException>(() =>
            AuthorityFixture.NewGrant().Consume(AuthorityFixture.Epoch, mutated, AuthorityFixture.Issued));

        Assert.Equal(ErrorCodes.ApprovalStale, error.Code);
    }

    [Fact]
    public void A_policy_change_after_the_request_makes_the_grant_stale()
    {
        ApprovalBinding changed = AuthorityFixture.Binding with { PolicyRevision = new PolicyRevision(Sha256Digest.Compute("new policy"u8)) };

        AuthorityException error = Assert.Throws<AuthorityException>(() =>
            AuthorityFixture.NewGrant().Consume(AuthorityFixture.Epoch, changed, AuthorityFixture.Issued));

        Assert.Equal(ErrorCodes.ApprovalStale, error.Code);
    }

    [Fact]
    public void A_grant_must_expire_after_it_is_given() =>
        Assert.Throws<ArgumentException>(static () => ApprovalGrant.Grant(
            new ApprovalId(1),
            new OperationId(2),
            AuthorityFixture.Epoch,
            AuthorityFixture.Binding,
            AuthorityFixture.Issued,
            AuthorityFixture.Issued.AddTicks(-1)));

    [Fact]
    public void A_grant_exposes_what_it_binds_to()
    {
        ApprovalGrant grant = AuthorityFixture.NewGrant();

        Assert.Equal(new ApprovalId(1), grant.Id);
        Assert.Equal(new OperationId(2), grant.OperationId);
        Assert.Equal(AuthorityFixture.Epoch, grant.Epoch);
        Assert.Equal(AuthorityFixture.Binding, grant.Binding);
        Assert.Equal(AuthorityFixture.Issued, grant.GrantedUtc);
        Assert.Equal(AuthorityFixture.Expires, grant.ExpiresUtc);
        Assert.Equal(AuthorityFixture.Binding.PolicyRevision.Digest.ToString(), grant.Binding.PolicyRevision.ToString());
    }

    [Fact]
    public void The_type_cannot_be_copied_or_constructed_from_outside()
    {
        Type type = typeof(ApprovalGrant);

        Assert.True(type.IsSealed);
        Assert.Empty(type.GetConstructors());
        Assert.DoesNotContain(typeof(ICloneable), type.GetInterfaces());
        Assert.NotNull(Attribute.GetCustomAttribute(type, typeof(SingleUseAttribute)));
    }

}
