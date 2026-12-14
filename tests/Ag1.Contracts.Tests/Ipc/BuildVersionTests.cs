using Ag1.Contracts.Ipc;

namespace Ag1.Contracts.Tests.Ipc;

public sealed class BuildVersionTests
{
    [Theory]
    [InlineData("0.1.0+16863e8a1b2c3d4e5f60718293a4b5c6d7e8f901", "0.1.0, commit 16863e8")]
    [InlineData("0.1.0+16863E8A1B2C3D4E5F60718293A4B5C6D7E8F901", "0.1.0, commit 16863e8")]
    [InlineData("0.1.0", "0.1.0")]
    [InlineData("0.1.0+local.build", "0.1.0")]
    [InlineData("0.1.0+abc", "0.1.0")]
    [InlineData("", "unknown")]
    [InlineData(null, "unknown")]
    public void A_build_names_its_version_and_its_short_commit_when_it_has_one(string? informational, string expected)
    {
        Assert.Equal(expected, BuildVersion.Describe(informational));
    }

    [Fact]
    public void This_build_names_the_commit_the_sdk_stamped_into_it()
    {
        string described = BuildVersion.Describe(typeof(BuildVersion).Assembly);

        // A build from a git checkout carries its commit; one from a source archive the version alone. Either way, never "unknown".
        Assert.Matches(@"^\d+\.\d+\.\d+(, commit [0-9a-f]{7})?$", described);
    }
}
