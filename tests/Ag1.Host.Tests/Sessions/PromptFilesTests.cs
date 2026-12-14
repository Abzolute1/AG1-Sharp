using Ag1.Contracts.Tools;
using Ag1.Domain.Containment;
using Ag1.Domain.Errors;
using Ag1.Host.Sessions;
using Ag1.Journal;
using Ag1.Security.Windows.Paths;
using Ag1.Testing.Journals;
using Ag1.Testing.Manifest;
using Microsoft.Win32.SafeHandles;

namespace Ag1.Host.Tests.Sessions;

/// <summary>
/// Files attached to a prompt (2026-12-03): a text file in the session's folder is placed in the message as <c>read</c> returns it, in a
/// block that states its length; a file that is not text, one outside the folder, one that is missing, and more than eight are refused
/// in words with nothing sent; for a chat with no folder, a file the owner picked elsewhere is copied into the chat's folder first, under a
/// name not taken yet, and nobody else may do so.
/// </summary>
public sealed class PromptFilesTests : IAsyncLifetime
{
    private readonly string _root = TestManifest.CreateFolder("ag1s-attach-");
    private TempJournal _journal = null!;
    private JournalWriter _writer = null!;
    private JournalReader _reader = null!;
    private SessionScript _session = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _journal = TempJournal.Create();
        _writer = await _journal.OpenWriterAsync();
        _session = await SessionScript.CreateAsync(_writer, _journal.Ids, _journal.Clock);
        _reader = _journal.OpenReader();
    }

    public async ValueTask DisposeAsync()
    {
        await _reader.DisposeAsync();
        await _writer.DisposeAsync();
        _journal.Dispose();
        TestManifest.DeleteFolder(_root);
    }

    [Fact]
    public async Task A_text_file_in_the_folder_is_placed_as_read_returns_it_and_what_cannot_be_attached_is_refused()
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, "project", "docs")).Parent!.FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "docs", "notes.txt"), "alpha\nbeta\n", Ct);
        await File.WriteAllBytesAsync(Path.Combine(folder, "image.png"), [0x89, 0x50, 0x4E, 0x47, 0, 0, 0, 1], Ct);
        await File.WriteAllTextAsync(Path.Combine(_root, "outside.txt"), "secret\n", Ct);
        PromptFiles files = Files(folder, home: Path.Combine(_root, "home"));

        string prompt = await files.PromptAsync(owner: true, _session.SessionId, "Summarise this.", [@"docs\notes.txt"], Ct);
        Ag1Exception binary = await Assert.ThrowsAnyAsync<Ag1Exception>(() => files.PromptAsync(owner: true, _session.SessionId, "Look.", ["image.png"], Ct));
        Ag1Exception missing = await Assert.ThrowsAnyAsync<Ag1Exception>(() => files.PromptAsync(owner: true, _session.SessionId, "Look.", ["gone.txt"], Ct));
        Ag1Exception escaping = await Assert.ThrowsAnyAsync<Ag1Exception>(() => files.PromptAsync(owner: true, _session.SessionId, "Look.", ["../outside.txt"], Ct));
        Ag1Exception elsewhere = await Assert.ThrowsAnyAsync<Ag1Exception>(() => files.PromptAsync(owner: true, _session.SessionId, "Look.", [Path.Combine(_root, "outside.txt")], Ct));
        Ag1Exception many = await Assert.ThrowsAnyAsync<Ag1Exception>(() => files.PromptAsync(owner: true, _session.SessionId, "Look.", [.. Enumerable.Repeat("docs/notes.txt", PromptFiles.MaxFiles + 1)], Ct));

        Assert.StartsWith("Summarise this.\n\n" + AttachedFileBlocks.Lead + "\n\n<attached-file path=\"docs/notes.txt\" chars=\"", prompt, StringComparison.Ordinal);
        Assert.Contains("{\"path\":\"docs/notes.txt\",\"sha256\":\"", prompt, StringComparison.Ordinal);
        Assert.Contains("\"lineCount\":2,\"totalLines\":2", prompt, StringComparison.Ordinal);
        Assert.Contains("alpha", prompt, StringComparison.Ordinal);
        Assert.EndsWith("\n</attached-file>", prompt, StringComparison.Ordinal);
        Assert.Equal(ErrorCodes.FileNotText, binary.Code);
        Assert.Contains("is neither a text file nor a PNG, JPEG, GIF, WebP or BMP image, so it cannot be attached.", binary.Message, StringComparison.Ordinal);
        Assert.Contains("gone.txt", missing.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", escaping.Message, StringComparison.Ordinal);
        Assert.Contains("outside this session's folder", elsewhere.Message, StringComparison.Ordinal);
        Assert.Contains("at most 8", many.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_chat_with_no_folder_takes_a_file_from_elsewhere_as_a_copy_only_from_the_owner_and_only_up_to_its_limit()
    {
        string home = Directory.CreateDirectory(Path.Combine(_root, "home")).FullName;
        string picked = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "downloads")).FullName, "plan.md");
        await File.WriteAllTextAsync(picked, "# Plan\nShip it.\n", Ct);
        string large = Path.Combine(_root, "downloads", "large.txt");
        await File.WriteAllBytesAsync(large, [.. Enumerable.Repeat((byte)'a', (int)PromptFiles.MaxCopyBytes + 1)], Ct);
        PromptFiles files = Files(home, home);

        string first = await files.PromptAsync(owner: true, _session.SessionId, "Read the plan.", [picked], Ct);
        string second = await files.PromptAsync(owner: true, _session.SessionId, "Again.", [picked], Ct);
        Ag1Exception automation = await Assert.ThrowsAnyAsync<Ag1Exception>(() => files.PromptAsync(owner: false, _session.SessionId, "Read.", [picked], Ct));
        Ag1Exception tooLarge = await Assert.ThrowsAnyAsync<Ag1Exception>(() => files.PromptAsync(owner: true, _session.SessionId, "Read.", [large], Ct));

        string copies = Path.Combine(home, PromptFiles.Folder, _session.SessionId.ToString());
        Assert.Contains($"path=\"{PromptFiles.Folder}/{_session.SessionId}/plan.md\"", first, StringComparison.Ordinal);
        Assert.Contains($"path=\"{PromptFiles.Folder}/{_session.SessionId}/plan (2).md\"", second, StringComparison.Ordinal);
        Assert.Contains("Ship it.", first, StringComparison.Ordinal);
        Assert.Equal(["plan (2).md", "plan.md"], Directory.GetFiles(copies).Select(Path.GetFileName).Order(StringComparer.Ordinal), StringComparer.Ordinal);
        Assert.Equal(ErrorCodes.RoleNotPermitted, automation.Code);
        Assert.Contains("larger than 1 MB", tooLarge.Message, StringComparison.Ordinal);
    }

    private PromptFiles Files(string folder, string home)
    {
        (ulong volume, UInt128 fileId) identity;
        using (SafeFileHandle root = NtFile.OpenDirectoryByPath(folder))
        {
            identity = NtFile.Identity(root);
        }

        var grant = new WorkspaceGrant(_session.WorkspaceId, folder, identity.volume, identity.fileId, "S-1-15-3-1", "S-1-15-3-2", "profile", "D:");
        return new PromptFiles((id, _) => ValueTask.FromResult<WorkspaceGrant?>(id == grant.WorkspaceId ? grant : null), _reader, home);
    }
}
