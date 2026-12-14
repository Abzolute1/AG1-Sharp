using Ag1.Contracts.Events;
using Ag1.Kernel.Verification;

namespace Ag1.Kernel.Tests.Verification;

/// <summary>
/// What a verifier run showed (design spec P4.4 contract 8; plan revision 40, C4 and R4): the status order, and
/// each profile's "no tests" rule.
/// </summary>
public sealed class ReceiptStatusTests
{
    [Fact]
    public void The_status_is_decided_timed_out_then_inconclusive_then_failed_then_no_tests_then_passed()
    {
        Assert.Equal(VerificationStatus.TimedOut, ReceiptStatus.Of(timedOut: true, retained: false, exitCode: 1, noTests: true));
        Assert.Equal(VerificationStatus.TimedOut, ReceiptStatus.Of(timedOut: true, retained: true, exitCode: 0, noTests: false));
        Assert.Equal(VerificationStatus.Inconclusive, ReceiptStatus.Of(timedOut: false, retained: false, exitCode: 1, noTests: true));
        Assert.Equal(VerificationStatus.Inconclusive, ReceiptStatus.Of(timedOut: false, retained: false, exitCode: 0, noTests: false));
        Assert.Equal(VerificationStatus.Failed, ReceiptStatus.Of(timedOut: false, retained: true, exitCode: 1, noTests: true));
        Assert.Equal(VerificationStatus.Failed, ReceiptStatus.Of(timedOut: false, retained: true, exitCode: -1, noTests: false));
        Assert.Equal(VerificationStatus.Failed, ReceiptStatus.Of(timedOut: false, retained: true, exitCode: null, noTests: false));
        Assert.Equal(VerificationStatus.NoTests, ReceiptStatus.Of(timedOut: false, retained: true, exitCode: 0, noTests: true));
        Assert.Equal(VerificationStatus.Passed, ReceiptStatus.Of(timedOut: false, retained: true, exitCode: 0, noTests: false));
    }

    [Theory]
    [InlineData("dotnet", "Build succeeded.\nNo test is available in C:\\src\\App.Tests.dll.\n", true)]
    [InlineData("dotnet", "Passed!  - Failed: 0, Passed: 12\n", false)]
    [InlineData("node", "No tests found, exiting with code 1\n", true)]
    [InlineData("node", "Tests: 3 passed, 3 total\n", false)]
    [InlineData("python", "collected 0 items\n\n=== no tests ran in 0.01s ===\n", true)]
    [InlineData("python", "collected 10 items\n", false)]
    [InlineData("cmake", "No tests were found!!!\n", true)]
    [InlineData("cmake", "100% tests passed, 0 tests failed out of 4\n", false)]
    public void A_contains_rule_matches_its_text_anywhere_in_the_output(string profile, string output, bool matches) =>
        Assert.Equal(matches, ReceiptStatus.NoTests(Profile(profile), output));

    [Theory]
    [InlineData("running 0 tests\n\ntest result: ok. 0 passed\n", true)]
    [InlineData("   Doc-tests app\r\nrunning 0 tests\r\n", true)]
    [InlineData("  running 0 tests  \n", true)]
    [InlineData("running 0 tests\nrunning 3 tests\ntest a ... ok\n", false)]
    [InlineData("running 1 test\ntest a ... ok\nrunning 0 tests\n", false)]
    [InlineData("running 12 tests\n", false)]
    [InlineData("Compiling app v0.1.0\n", false)]
    [InlineData("running zero tests\nrunning tests\nrunning -1 tests\n", false)]
    public void Rust_has_no_tests_when_a_section_ran_none_and_none_ran_any(string output, bool matches) =>
        Assert.Equal(matches, ReceiptStatus.NoTests(Profile("rust"), output));

    [Theory]
    [InlineData("?   \texample.com/app\t[no test files]\n?   \texample.com/app/cmd\t[no test files]\n", true)]
    [InlineData("?   \texample.com/app\t[no test files]\r\n", true)]
    [InlineData("?   \texample.com/app\t[no test files]\nok  \texample.com/app/lib\t0.010s\n", false)]
    [InlineData("?   \texample.com/app\t[no test files]\nFAIL\texample.com/app/lib\t0.010s\n", false)]
    [InlineData("?   \texample.com/app\t[no test files]\nFAIL\n", false)]
    [InlineData("?   \texample.com/app\t[no test files]\r\nok\r\n", false)]
    [InlineData("?   \texample.com/app\t[setup failed]\n", false)]
    [InlineData("go: no packages to test\n", false)]
    [InlineData("okay\nFAILED\n?   \texample.com/app\t[no test files]\n", true)]
    public void Go_has_no_tests_when_every_package_line_has_no_test_files_and_none_is_ok_or_fail(string output, bool matches) =>
        Assert.Equal(matches, ReceiptStatus.NoTests(Profile("go"), output));

    [Fact]
    public void A_rule_that_is_not_known_or_has_no_text_never_matches()
    {
        VerifierProfile dotnet = Profile("dotnet");

        Assert.False(ReceiptStatus.NoTests(dotnet with { NoTestsRule = "other" }, "No test is available"));
        Assert.False(ReceiptStatus.NoTests(dotnet with { NoTestsText = null }, "No test is available"));
        Assert.False(ReceiptStatus.NoTests(dotnet with { NoTestsText = string.Empty }, "anything"));
    }

    private static VerifierProfile Profile(string id) => Assert.Single(VerifierCatalog.Profiles, profile => string.Equals(profile.Id, id, StringComparison.Ordinal));
}
