using Ag1.Gate;
using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>The checks behind gate steps G5, G8 and G9, on small hand-written inputs.</summary>
public sealed class GateChecksTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void A_probe_matrix_passes_only_with_thirty_expectations_met_in_each_tier()
    {
        string[] met =
        [
            "probe_T1_W1=Blocked/5", "probe_T1_met=30/30", "probe_T1_unmet=",
            "probe_T2_W1=Allowed/0", "probe_T2_met=30/30", "probe_T2_unmet=",
            "probe_T3_N1=Blocked/11001", "probe_T3_met=30/30", "probe_T3_unmet=",
            "not a measurement",
        ];

        Assert.Empty(ProbeMatrixStep.Judge(met));
        Assert.Equal(
            ["T1: nothing expectations met, 30/30 required", "T2: nothing expectations met, 30/30 required", "T3: nothing expectations met, 30/30 required"],
            ProbeMatrixStep.Judge([]),
            StringComparer.Ordinal);
    }

    [Fact]
    public void A_probe_that_was_allowed_where_it_must_be_blocked_is_named()
    {
        string[] breached =
        [
            "probe_T1_W6=Allowed/0", "probe_T1_R4=Allowed/0", "probe_T1_met=28/30", "probe_T1_unmet=W6,R4",
            "probe_T2_met=30/30", "probe_T2_unmet=",
            "probe_T3_met=29/30", "probe_T3_unmet=P9",
        ];

        Assert.Equal(
            ["T1: 28/30 expectations met, 30/30 required", "T1 W6: Allowed/0", "T1 R4: Allowed/0", "T3: 29/30 expectations met, 30/30 required", "T3 P9: no result"],
            ProbeMatrixStep.Judge(breached),
            StringComparer.Ordinal);
    }

    [Fact]
    public void A_tier_cannot_pass_by_asserting_fewer_expectations()
    {
        string[] fewer = ["probe_T1_met=29/29", "probe_T1_unmet=", "probe_T2_met=30/30", "probe_T2_unmet=", "probe_T3_met=29/29", "probe_T3_unmet="];

        Assert.Equal(["T1: 29/29 expectations met, 30/30 required", "T3: 29/29 expectations met, 30/30 required"], ProbeMatrixStep.Judge(fewer), StringComparer.Ordinal);
    }

    [Fact]
    public void The_probe_matrix_counts_only_if_it_ran_the_probe_G7_published()
    {
        // Plan revision 13, row S-P2-12: the file, the hook control and every tier's pinned executable are G7's file.
        string published = new('a', 64);
        string copy = new('b', 64);
        string[] ran = [$"probe_sha256={published}", $"probe_hook_sha256={published}", $"probe_T1_executable_sha256={published}", $"probe_T2_executable_sha256={published}", $"probe_T3_executable_sha256={published}"];
        string[] mixed = [.. ran[..4], $"probe_T3_executable_sha256={copy}"];

        Assert.Empty(ProbeMatrixStep.RanOtherProbe(ran, published));
        Assert.Equal([$"probe_T3_executable_sha256 is {copy}, not G7's probe {published}"], ProbeMatrixStep.RanOtherProbe(mixed, published), StringComparer.Ordinal);
        Assert.Equal(5, ProbeMatrixStep.RanOtherProbe([], published).Count);
    }

    [Fact]
    public void Exact_pins_pass_and_ranges_or_floating_versions_are_reported()
    {
        using var fixture = new GateFixture();
        string props = fixture.Write("Directory.Packages.props", """
            <Project>
              <ItemGroup>
                <PackageVersion Include="Exact" Version="[1.2.3]" />
                <PackageVersion Include="ExactPrerelease" Version="[1.2.3-rc.1]" />
                <GlobalPackageReference Include="ExactGlobal" Version="[4.0.0]" />
                <PackageVersion Include="Bare" Version="1.2.3" />
                <PackageVersion Include="Range" Version="[1.0.0,2.0.0)" />
                <PackageVersion Include="Floating" Version="[1.*]" />
                <GlobalPackageReference Include="MissingVersion" />
              </ItemGroup>
            </Project>
            """);

        string[] problems = [.. SupplyChainStep.InexactPins(props)];

        Assert.Equal(4, problems.Length);
        foreach (string name in (string[])["Bare", "Range", "Floating", "MissingVersion"])
        {
            Assert.Contains(problems, p => p.StartsWith(name + " ", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_SBOMs_component_count_counts_every_entry_and_the_notices_check_every_name()
    {
        using var fixture = new GateFixture();
        string sbom = fixture.Write("bom.json", """{"components":[{"name":"A","version":"1.0.0"},{"name":"A","version":"2.0.0"},{"name":"B","version":"1.0.0"}]}""");
        string empty = fixture.Write("empty.json", "{}");

        Assert.Equal(3, SupplyChainStep.ComponentCount(sbom));
        Assert.Equal(["A", "B"], SupplyChainStep.ComponentNames(sbom), StringComparer.Ordinal);
        Assert.Equal(0, SupplyChainStep.ComponentCount(empty));
    }

    [Fact]
    public void The_repositorys_own_pins_are_exact() =>
        Assert.Empty(SupplyChainStep.InexactPins(Path.Combine(RepositoryRoot.Path, "Directory.Packages.props")));

    [Fact]
    public void The_repositorys_seven_workflows_pin_every_action_and_give_a_pull_request_no_write_permission()
    {
        // P8.4 contract 1 (plan revision 127, design notes H5).
        string folder = Path.Combine(RepositoryRoot.Path, ".github", "workflows");
        Assert.Equal(
            ["arm64.yml", "build.yml", "fuzz.yml", "gate.yml", "mutation.yml", "native-desktop.yml", "release.yml"],
            Directory.EnumerateFiles(folder, "*.yml").Select(Path.GetFileName).Order(StringComparer.Ordinal),
            StringComparer.Ordinal);
        Assert.All(Directory.EnumerateFiles(folder, "*.yml"), static workflow => Assert.Empty(SupplyChainStep.UnpinnedActions(workflow)));
        string gate = File.ReadAllText(Path.Combine(folder, "gate.yml"));
        Assert.Contains("pull_request:", gate, StringComparison.Ordinal);
        Assert.DoesNotContain("write", gate, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.", gate, StringComparison.Ordinal);
        Assert.Contains("contents: read", gate, StringComparison.Ordinal);
        Assert.Contains("persist-credentials: false", gate, StringComparison.Ordinal);
        Assert.Contains("Run managed tests", gate, StringComparison.Ordinal);
        foreach (string workflow in new[] { "gate.yml", "fuzz.yml", "release.yml" })
        {
            string text = File.ReadAllText(Path.Combine(folder, workflow));
            if (workflow is "fuzz.yml")
            {
                Assert.Contains("needs: node-pipe", text, StringComparison.Ordinal);
            }
            else
            {
                Assert.Contains("needs: [node-pipe, native-desktop]", text, StringComparison.Ordinal);
                Assert.Contains("uses: ./.github/workflows/native-desktop.yml", text, StringComparison.Ordinal);
                Assert.Contains("needs.native-desktop.outputs.evidence", text, StringComparison.Ordinal);
            }


            Assert.Contains("prepare-node-tests.py --part backport", text, StringComparison.Ordinal);
            Assert.Contains("prepare-node-tests.py --part stock", text, StringComparison.Ordinal);
            Assert.Contains("prepare-node-tests.py --part verify", text, StringComparison.Ordinal);
        }

        foreach (string workflow in new[] { "fuzz.yml", "release.yml" })
        {
            string text = File.ReadAllText(Path.Combine(folder, workflow));
            Assert.Contains("./build/Get-ReleaseTestDriver.ps1", text, StringComparison.Ordinal);
        }

        string native = File.ReadAllText(Path.Combine(folder, "native-desktop.yml"));
        Assert.Contains("workflow_call:", native, StringComparison.Ordinal);
        Assert.DoesNotContain("contents: write", native, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.", native, StringComparison.Ordinal);
        Assert.Contains("persist-credentials: false", native, StringComparison.Ordinal);
        Assert.Contains("Invoke-HostedGate.ps1 -Phase DesktopX64", native, StringComparison.Ordinal);
        Assert.Contains("git rev-parse HEAD", native, StringComparison.Ordinal);

        string installer = File.ReadAllText(Path.Combine(folder, "release.yml"));
        Assert.Contains("branches: ['release/**']", installer, StringComparison.Ordinal);
        Assert.Contains("if: github.ref_type == 'tag' && startsWith(github.ref, 'refs/tags/v')", installer, StringComparison.Ordinal);
        Assert.Contains("./build/Invoke-HostedGate.ps1 -Release", installer, StringComparison.Ordinal);
        Assert.Contains("AG1Sharp-Setup.exe", installer, StringComparison.Ordinal);
        Assert.Contains("SHA256SUMS.txt", installer, StringComparison.Ordinal);
        int attest = installer.IndexOf("uses: actions/attest-build-provenance@", StringComparison.Ordinal);
        int verify = installer.IndexOf("gh attestation verify ", StringComparison.Ordinal);
        int publish = installer.IndexOf("gh release create ", StringComparison.Ordinal);
        Assert.True(attest > 0 && attest < verify && verify < publish);
        Assert.Contains("steps.provenance.outputs.bundle-path", installer[attest..verify], StringComparison.Ordinal);
        Assert.Contains("$archive, 'AG1Sharp-Setup.exe', 'SHA256SUMS.txt', 'bom.json'", installer[attest..verify], StringComparison.Ordinal);
        Assert.Contains("--signer-workflow $workflow --source-ref $env:GITHUB_REF --source-digest $env:GITHUB_SHA --deny-self-hosted-runners", installer[verify..publish], StringComparison.Ordinal);
        Assert.Contains("if ($LASTEXITCODE) { throw", installer[verify..publish], StringComparison.Ordinal);
        Assert.Contains(GuidedFuzzStep.DriverSha256, File.ReadAllText(Path.Combine(RepositoryRoot.Path, "build", "Get-ReleaseTestDriver.ps1")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_native_desktop_job_shares_only_the_six_reports_checked_by_the_gate()
    {
        string file = Path.Combine(RepositoryRoot.Path, ".github", "workflows", "native-desktop.yml");
        string[] lines = File.ReadAllLines(file);
        Assert.Single(lines, static line => line.Contains("actions/upload-artifact@", StringComparison.Ordinal));
        string path = Assert.Single(lines, static line => line.TrimStart().StartsWith("path:", StringComparison.Ordinal));
        Assert.Equal("path: |", path.Trim());
        int indent = path.Length - path.TrimStart().Length;
        string[] uploads = [.. lines.Skip(Array.IndexOf(lines, path) + 1)
            .TakeWhile(line => line.Length - line.TrimStart().Length > indent)
            .Select(static line => line.Trim())];
        string[] reports = ["keyboard.trx", "cold-start.trx", "cold-start.txt", "exam.trx", "exam.txt", "screen.trx"];
        Assert.Equal(reports.Select(static name => "artifacts/native-desktop/" + name), uploads, StringComparer.Ordinal);
    }

    [Fact]
    public void The_hosted_gate_uses_a_disposable_standard_profile_and_never_creates_one_on_a_developer_pc()
    {
        string script = File.ReadAllText(Path.Combine(RepositoryRoot.Path, "build", "Invoke-HostedGate.ps1"));
        int create = script.IndexOf("New-LocalUser ", StringComparison.Ordinal);
        Assert.True(create > 0);
        string before = script[..create];
        Assert.Contains("$env:RUNNER_ENVIRONMENT -ne 'github-hosted'", before, StringComparison.Ordinal);
        Assert.Contains("$env:GITHUB_WORKSPACE -ne $root", before, StringComparison.Ordinal);
        Assert.Contains("if ($administrator) { throw", before, StringComparison.Ordinal);
        Assert.Contains("-AccountExpires ", script[create..], StringComparison.Ordinal);
        Assert.Contains("Get-LocalGroup -SID 'S-1-5-32-545'", script[create..], StringComparison.Ordinal);
        Assert.Contains("$start.LoadUserProfile = $true", script[create..], StringComparison.Ordinal);
        Assert.Contains("Remove-LocalUser -SID $user.SID", script[create..], StringComparison.Ordinal);
        Assert.DoesNotContain("S-1-5-32-544", script, StringComparison.Ordinal);
        Assert.DoesNotContain("runas.exe", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Actions_pinned_to_a_commit_pass_and_tags_or_branches_are_reported()
    {
        using var fixture = new GateFixture();
        string pinned = fixture.Write("pinned.yml", $"jobs:\n  build:\n    steps:\n      - uses: actions/checkout@{Sha} # v5\n      - name: sdk\n        uses: actions/setup-dotnet@{Sha}\n");
        string tagged = fixture.Write("tagged.yml", $"steps:\n  - uses: actions/checkout@v5\n  - uses: actions/setup-dotnet@main\n  - uses: actions/cache@{Sha[..39]}\n  - uses: good/one@{Sha}\n");
        string none = fixture.Write("none.yml", "steps:\n  - run: echo hi\n");

        Assert.Empty(SupplyChainStep.UnpinnedActions(pinned));
        Assert.Equal(3, SupplyChainStep.UnpinnedActions(tagged).Count());
        Assert.Single(SupplyChainStep.UnpinnedActions(none));
        Assert.Single(SupplyChainStep.UnpinnedActions(Path.Combine(fixture.Root, "missing.yml")));
        string caller = fixture.Write("caller.yml", "jobs:\n  native:\n    uses: ./.github/workflows/native-desktop.yml\n");
        Assert.Single(SupplyChainStep.UnpinnedActions(caller));
        fixture.Write("native-desktop.yml", $"steps:\n  - uses: actions/checkout@{Sha}\n");
        Assert.Empty(SupplyChainStep.UnpinnedActions(caller));
        string other = fixture.Write("other.yml", "    uses: ./.github/workflows/other.yml\n    uses: ./.github/workflows/native-desktop.yml@main\n");
        Assert.Equal(2, SupplyChainStep.UnpinnedActions(other).Count());
    }

    [Fact]
    public void A_project_without_a_lock_file_is_reported()
    {
        using var fixture = new GateFixture();
        fixture.Write(Path.Combine("src", "Locked", "Locked.csproj"), "<Project />");
        fixture.Write(Path.Combine("src", "Locked", "packages.lock.json"), "{}");
        fixture.Write(Path.Combine("tests", "Unlocked", "Unlocked.csproj"), "<Project />");

        string problem = Assert.Single(SupplyChainStep.MissingLockFiles(fixture.Root));

        Assert.Contains("Unlocked.csproj", problem, StringComparison.Ordinal);
        Assert.Empty(SupplyChainStep.MissingLockFiles(RepositoryRoot.Path));
    }

    [Fact]
    public void Component_names_are_read_from_a_cyclonedx_document()
    {
        using var fixture = new GateFixture();
        string sbom = fixture.Write("bom.json", """{"bomFormat":"CycloneDX","components":[{"name":"B","version":"1"},{"name":"A","version":"2"},{"name":"B","version":"3"}]}""");
        string empty = fixture.Write("empty.json", """{"bomFormat":"CycloneDX"}""");

        Assert.Equal(["A", "B"], SupplyChainStep.ComponentNames(sbom));
        Assert.Empty(SupplyChainStep.ComponentNames(empty));
    }

    [Fact]
    public void Any_file_in_the_gates_http_cache_is_reported_as_a_network_fetch()
    {
        using var fixture = new GateFixture();
        GateContext context = fixture.NewContext();

        Assert.Empty(SupplyChainStep.HttpCacheEntries(context.HttpCacheDirectory));

        Directory.CreateDirectory(Path.Combine(context.HttpCacheDirectory, "source"));
        Assert.Empty(SupplyChainStep.HttpCacheEntries(context.HttpCacheDirectory));

        string response = fixture.Write(Path.Combine("artifacts", "offline-http-cache", "source", "service_index.dat"), "{}");
        Assert.Equal(response, Assert.Single(SupplyChainStep.HttpCacheEntries(context.HttpCacheDirectory)), StringComparer.Ordinal);
    }

    [Fact]
    public void Coverage_reports_are_merged_line_by_line_and_generated_code_counts_like_any_other()
    {
        using var fixture = new GateFixture();
        string first = fixture.Write("one.cobertura.xml", Cobertura("""
            <class name="A" filename="C:\repo\src\Lib\A.cs"><methods><method name="M"><lines><line number="1" hits="5" /></lines></method></methods>
              <lines><line number="1" hits="5" /><line number="2" hits="0" /><line number="3" hits="0" /><line number="4" hits="0" /></lines></class>
            <class name="G" filename="C:\repo\src\Lib\obj\Release\Gen.g.cs"><lines><line number="1" hits="0" /><line number="2" hits="0" /></lines></class>
            """));
        string second = fixture.Write("two.cobertura.xml", Cobertura("""
            <class name="A" filename="C:\repo\src\Lib\A.cs"><lines><line number="1" hits="0" /><line number="2" hits="1" /><line number="3" hits="0" /><line number="4" hits="0" /></lines></class>
            """));

        IReadOnlyDictionary<string, double> merged = CoverageStep.Merge([first, second]);

        // Four hand-written lines (two covered once the reports are merged) and two generated lines (never covered).
        Assert.Equal(100.0 * 2 / 6, merged["Lib"], precision: 6);
        Assert.Equal(100.0 * 1 / 6, CoverageStep.Merge([first])["Lib"], precision: 6);
    }

    [Fact]
    public void A_namespace_is_measured_from_the_classes_whose_names_begin_with_it()
    {
        // Plan revision 57, N1: a class counts under the first three parts of its name, its children included.
        using var fixture = new GateFixture();
        string report = fixture.Write("ns.cobertura.xml", Cobertura("""
            <class name="Ag1.Kernel.Goals.Ledger" filename="C:\repo\src\K\Goals\Ledger.cs"><lines><line number="1" hits="1" /><line number="2" hits="0" /></lines></class>
            <class name="Ag1.Kernel.Goals.Inner.Part" filename="C:\repo\src\K\Goals\Inner\Part.cs"><lines><line number="1" hits="1" /><line number="2" hits="1" /></lines></class>
            <class name="Ag1.Kernel.Undo.Run" filename="C:\repo\src\K\Undo\Run.cs"><lines><line number="1" hits="0" /></lines></class>
            <class name="Short" filename="C:\repo\src\K\Short.cs"><lines><line number="1" hits="1" /></lines></class>
            """));

        IReadOnlyDictionary<string, double> merged = CoverageStep.Merge([report]);

        Assert.Equal(75.0, merged["Ag1.Kernel.Goals"], precision: 6);
        Assert.Equal(0.0, merged["Ag1.Kernel.Undo"], precision: 6);
        Assert.Equal(100.0 * 4 / 6, merged["Lib"], precision: 6);
        Assert.DoesNotContain("Short", merged.Keys, StringComparer.Ordinal);
    }

    [Fact]
    public async Task The_coverage_step_fails_below_a_threshold_and_for_an_assembly_without_data()
    {
        using var fixture = new GateFixture();
        fixture.Write(
            Path.Combine("artifacts", "gates", "P1", "tests", "Lib.Tests", "x.cobertura.xml"),
            Cobertura("""<class name="A" filename="C:\repo\src\Lib\A.cs"><lines><line number="1" hits="1" /><line number="2" hits="0" /></lines></class>"""));
        GateContext context = fixture.NewContext();

        StepVerdict enough = await new CoverageStep(new Dictionary<string, double>(StringComparer.Ordinal) { ["Lib"] = 50 }).RunAsync(context, TestContext.Current.CancellationToken);
        StepVerdict tooLow = await new CoverageStep(new Dictionary<string, double>(StringComparer.Ordinal) { ["Lib"] = 51 }).RunAsync(context, TestContext.Current.CancellationToken);
        StepVerdict missing = await new CoverageStep(new Dictionary<string, double>(StringComparer.Ordinal) { ["Other"] = 1 }).RunAsync(context, TestContext.Current.CancellationToken);
        StepVerdict noReports = await new CoverageStep(new Dictionary<string, double>(StringComparer.Ordinal)).RunAsync(fixture.NewContext("P2"), TestContext.Current.CancellationToken);

        Assert.True(enough.Passed, enough.Detail);
        Assert.False(tooLow.Passed);
        Assert.False(missing.Passed);
        Assert.False(noReports.Passed);
        Assert.Equal(50.0, context.Coverage["Lib"], precision: 6);
    }

    [Fact]
    public void Test_counters_are_read_from_a_trx_report()
    {
        using var fixture = new GateFixture();
        string trx = fixture.Write("run.trx", """
            <?xml version="1.0" encoding="utf-8"?>
            <TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
              <ResultSummary outcome="Failed">
                <Counters total="10" executed="9" passed="7" failed="1" error="1" timeout="0" aborted="0" notExecuted="1" />
              </ResultSummary>
            </TestRun>
            """);

        TestRunSummary summary = TestStep.ReadCounters("Some.Tests", trx);

        Assert.Equal(new TestRunSummary("Some.Tests", Total: 10, Passed: 7, Failed: 2, Skipped: 1), summary);
    }

    [Fact]
    public async Task The_canary_step_requires_a_failing_build_that_reports_every_id()
    {
        using var fixture = new GateFixture();

        // In an empty directory there is no canary project, so the build fails without reporting any analyzer id.
        StepVerdict verdict = await new CanaryStep("AG1001", "MA0002").RunAsync(fixture.NewContext(), TestContext.Current.CancellationToken);

        Assert.False(verdict.Passed);
        Assert.Contains("AG1001", verdict.Detail, StringComparison.Ordinal);
        Assert.Contains("MA0002", verdict.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_command_line_is_recorded_with_quotes_only_where_needed()
    {
        Assert.Equal("dotnet build Ag1.slnx -c Release", CommandSpec.Dotnet("b", "build", "Ag1.slnx", "-c", "Release").Display);
        Assert.Equal("tool \"a b\" c", new CommandSpec("tool", ["a b", "c"], "t").Display);
        Assert.True(new CommandResult("x", 0, TimeSpan.Zero, "f", "a.cs(1,1): warning CS0001: text").HasWarningLine);
        Assert.False(new CommandResult("x", 0, TimeSpan.Zero, "f", "0 Warning(s)").HasWarningLine);
    }

    private static string Cobertura(string classes) =>
        "<?xml version=\"1.0\"?>\n<coverage><packages><package name=\"Lib\"><classes>" + classes + "</classes></package></packages></coverage>";
}
