using Ag1.Probe.Tests.Support;

namespace Ag1.Probe.Tests.Probe;

/// <summary>
/// Design spec P2.7 and P2.10: after the matrix run has revoked its grants and removed its canaries, nothing
/// of it is left on the machine.
/// </summary>
[Collection(OneMatrixRun.Name)]
public sealed class CleanlinessTests
{
    private readonly CleanReport _clean;

    public CleanlinessTests(MatrixRun run) => _clean = run.Clean!;

    [Fact]
    public void Both_workspace_roots_have_their_descriptors_back() => Assert.True(_clean.DescriptorDifferences is null, _clean.DescriptorDifferences);

    [Fact]
    public void No_profile_of_the_run_is_registered_any_more() => Assert.Empty(_clean.ProfilesLeft);

    [Fact]
    public void No_profile_directory_of_the_run_is_left_under_packages() => Assert.Empty(_clean.PackageDirectoriesLeft);

    [Fact]
    public void No_session_scratch_directory_is_left() => Assert.Empty(_clean.SessionDirectoriesLeft);

    [Fact]
    public void The_canary_credential_is_gone() => Assert.False(_clean.CanaryCredentialLeft);

    [Fact]
    public void The_canary_variable_never_left_this_process()
    {
        // It is set here, in the Host, for the whole run; that no tier saw it is probe R6.
        Assert.NotNull(Environment.GetEnvironmentVariable(MatrixRun.CanaryVariable));
    }
}
