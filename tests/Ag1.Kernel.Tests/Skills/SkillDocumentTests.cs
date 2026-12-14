using System.Text;
using Ag1.Kernel.Skills;
using Ag1.Testing;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// Compatibility with the published skill format (skills of 2026-12-10): fixture skills written for AG1, under <c>fixtures/skills</c>, use
/// every field the Agent Skills specification and Claude Code define; each is honoured, shown to the owner only, ignored with a note, or,
/// for a command to run before reading, left as text with a note. A skill with no description, or a name outside the format's rules, is
/// refused with the reason; a name that is not its folder's is used with a note; a long body is read whole.
/// </summary>
public sealed class SkillDocumentTests
{
    private static SkillDocument Fixture(string folder)
    {
        byte[] bytes = File.ReadAllBytes(RepositoryPaths.Fixture("skills", folder, "SKILL.md"));
        SkillDocument? read = SkillDocument.Parse(folder, bytes, out string? problem);
        Assert.Null(problem);
        return read!;
    }

    private static SkillDocument? Text(string text, out string? problem, string folder = "demo") =>
        SkillDocument.Parse(folder, Encoding.UTF8.GetBytes(text), out problem);

    [Fact]
    public void Every_published_field_is_honoured_shown_to_the_owner_or_ignored_with_a_note()
    {
        SkillDocument skill = Fixture("all-fields");

        Assert.Equal("all-fields", skill.Name);
        Assert.StartsWith("Writes release notes for a version from the merged changes.", skill.Description, StringComparison.Ordinal);
        Assert.Equal("Also when the user mentions a changelog for a tag, or asks what is new in a release.", skill.WhenToUse);
        Assert.Equal(skill.Description + " " + skill.WhenToUse, skill.Listing);
        Assert.True(skill.ModelInvocable);
        Assert.True(skill.UserInvocable);
        Assert.Equal("[from-tag] [to-tag]", skill.ArgumentHint);
        Assert.Equal(["from", "to"], skill.Arguments);
        Assert.Equal("MIT. LICENSE.txt has the terms", skill.License);
        Assert.Equal("Needs git on the PATH.", skill.Compatibility);
        Assert.Equal([new("author", "ag1-fixtures"), new("version", "1.2")], skill.Metadata);
        Assert.StartsWith("# Release notes", skill.Body, StringComparison.Ordinal);
        Assert.Equal(2, skill.Commands);

        foreach (string ignored in (string[])["allowed-tools", "disallowed-tools", "model", "effort", "context", "agent", "hooks", "paths", "shell"])
        {
            Assert.Contains(SkillFields.Ignored[ignored], skill.Notes, StringComparer.Ordinal);
        }

        Assert.Contains("it asks for 2 command(s) to be run before it is read (!`...`); AG1 runs none of them and leaves them as text", skill.Notes, StringComparer.Ordinal);
        Assert.Equal(10, skill.Notes.Count);
    }

    [Fact]
    public void The_switches_for_the_model_and_the_owner_are_honoured()
    {
        Assert.False(Fixture("owner-only").ModelInvocable);
        Assert.True(Fixture("owner-only").UserInvocable);
        Assert.True(Fixture("menu-hidden").ModelInvocable);
        Assert.False(Fixture("menu-hidden").UserInvocable);
    }

    [Fact]
    public void A_name_that_is_not_its_folders_is_used_with_a_note()
    {
        SkillDocument skill = Fixture("misnamed-folder");

        Assert.Equal("named-otherwise", skill.Name);
        Assert.Equal(["its name named-otherwise is not its folder's name misnamed-folder; it is known as named-otherwise"], skill.Notes);
    }

    [Fact]
    public void A_skill_with_no_description_is_refused_with_the_reason()
    {
        Assert.Null(SkillDocument.Parse("no-description", File.ReadAllBytes(RepositoryPaths.Fixture("skills", "no-description", "SKILL.md")), out string? problem));
        Assert.Equal("it has no description, so no model could know when to use it", problem);
    }

    [Fact]
    public void An_unquoted_colon_and_a_folded_block_are_read_leniently()
    {
        Assert.Equal("Checks links in Markdown files. Use when: the user asks to find broken links", Fixture("colon-in-description").Description);
        Assert.Equal("Reviews a pull request's description against the team's template. Use when the user asks whether a description is complete.", Fixture("folded-description").Description);
    }

    [Fact]
    public void A_long_body_is_read_whole()
    {
        SkillDocument skill = Fixture("long-body");

        Assert.True(Encoding.UTF8.GetByteCount(skill.Body) > 16 * 1024);
        Assert.EndsWith("Step 300: this line is here so that the body of this skill is longer than sixteen KiB in all.", skill.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no front matter", "it does not begin with front matter: a line of three dashes, the fields, and another line of three dashes")]
    [InlineData("---\nname: demo\ndescription: d\n", "its front matter is never closed by a second line of three dashes")]
    [InlineData("---\nname: Demo\ndescription: d\n---\nx", "its name 'Demo' has characters other than a-z, 0-9 and -")]
    [InlineData("---\nname: de--mo\ndescription: d\n---\nx", "its name 'de--mo' starts or ends with a hyphen or has two together")]
    [InlineData("---\nname: skill:x\ndescription: d\n---\nx", "its name 'skill:x' has characters other than a-z, 0-9 and -")]
    public void A_skill_AG1_cannot_use_is_refused_with_the_reason(string text, string why)
    {
        Assert.Null(Text(text, out string? problem));
        Assert.Equal(why, problem);
    }

    [Fact]
    public void A_skill_with_no_name_takes_its_folders_and_quoted_values_and_lists_are_read()
    {
        SkillDocument? skill = Text("---\r\ndescription: \"Say \\\"hi\\\".\"\r\narguments: [one, 'two']\r\nuser-invocable: maybe\r\nflavour: x\r\n---\r\n\r\nBody.\r\n", out string? problem, "greeter");

        Assert.Null(problem);
        Assert.Equal(("greeter", "Say \"hi\".", "Body."), (skill!.Name, skill.Description, skill.Body));
        Assert.Equal(["one", "two"], skill.Arguments);
        Assert.True(skill.UserInvocable);
        Assert.Equal(
            ["it has no name, so its folder's name is used", SkillFields.Unknown("flavour"), "user-invocable is 'maybe', not true or false, so it is taken as true"],
            skill.Notes);
    }

    [Fact]
    public void A_skill_md_larger_than_AG1_reads_or_not_utf8_is_refused()
    {
        Assert.Null(SkillDocument.Parse("big", new byte[SkillDocument.MaxBytes + 1], out string? big));
        Assert.Null(SkillDocument.Parse("bad", [0x2D, 0xFF], out string? bad));

        Assert.Equal("its SKILL.md has 65,537 bytes, more than the 65,536 AG1 reads", big);
        Assert.Equal("its SKILL.md is not UTF-8 text", bad);
    }

    [Fact]
    public void A_folders_digest_changes_with_any_file_and_the_changed_files_are_named()
    {
        SkillFile[] before = [new("SKILL.md", "sha256:" + new string('a', 64), 10), new("scripts/x.py", "sha256:" + new string('b', 64), 5)];
        SkillFile[] after = [new("SKILL.md", "sha256:" + new string('a', 64), 10), new("scripts/x.py", "sha256:" + new string('c', 64), 5), new("new.md", "sha256:" + new string('d', 64), 1)];

        Assert.Equal(SkillDigest.Of(before), SkillDigest.Of(before.Reverse()));
        Assert.NotEqual(SkillDigest.Of(before), SkillDigest.Of(after), StringComparer.Ordinal);
        Assert.Equal(["new.md (added)", "scripts/x.py (changed)"], SkillDigest.Changed(before, after));
        Assert.Equal(["new.md (removed)", "scripts/x.py (changed)"], SkillDigest.Changed(after, before));
    }
}
