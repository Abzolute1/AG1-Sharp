using Ag1.Gate.Steps;

namespace Ag1.Analyzers.Tests.Gate;

/// <summary>
/// The exam's map (<c>build/Ag1.Gate/Steps/Exam.cs</c>; design notes H13) names only test classes that exist:
/// a class renamed or moved would otherwise fail G12 with nothing run, and only in the gate.
/// </summary>
public sealed class ExamMapTests
{
    public static TheoryData<string, string> Evidence =>
        [.. Exam.Items.SelectMany(static item => item.Evidence).Where(static evidence => !string.Equals(evidence.Project, ExamItem.GateStep, StringComparison.Ordinal)).Distinct().Select(static evidence => (evidence.Project, evidence.Class))];

    [Theory]
    [MemberData(nameof(Evidence))]
    public void Every_evidence_class_is_declared_in_its_test_project(string project, string fullName)
    {
        int dot = fullName.LastIndexOf('.');
        string space = "namespace " + fullName[..dot] + ";";
        string declaration = "class " + fullName[(dot + 1)..];
        string root = Path.Combine(RepositoryRoot.Path, "tests", project);

        Assert.True(Directory.Exists(root), "no test project " + project);
        Assert.Contains(
            Directory.EnumerateFiles(root, fullName[(dot + 1)..] + ".cs", SearchOption.AllDirectories),
            file => File.ReadAllText(file) is var text && text.Contains(space, StringComparison.Ordinal) && text.Contains(declaration, StringComparison.Ordinal));
    }

    [Fact]
    public void Only_ids_with_their_reason_stated_are_open()
    {
        Assert.Equal(["EX-A7", "EX-C4"], Exam.Items.Where(static item => item.Gap is not null).Select(static item => item.Id), StringComparer.Ordinal);
        Assert.StartsWith("not built: waits for", Exam.Items.Single(static item => item.Id is "EX-A7").Gap!, StringComparison.Ordinal);
        Assert.StartsWith("blocked, B-P8-02", Exam.Items.Single(static item => item.Id is "EX-C4").Gap!, StringComparison.Ordinal);
    }
}
