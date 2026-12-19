using Ag1.Domain.Containment;
using Ag1.Domain.Primitives;
using Ag1.Domain.Providers;
using Ag1.Domain.Secrets;
using Ag1.Host.Mcp.Catalog;
using Ag1.Host.Tests.Mcp.Catalog.Support;
using Ag1.Mcp.Trust;

namespace Ag1.Host.Tests.Mcp.Catalog;

/// <summary>Recovery after a process stops between the vault write and the registration reply.</summary>
public sealed class CatalogPendingTests : IDisposable
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly TestFolder _folder = new();
    private readonly MemorySecrets _vault = new();
    private readonly byte[] _key = new byte[32];

    public void Dispose() => _folder.Dispose();

    [Fact]
    public async Task Only_the_unclaimed_key_is_removed_on_restart_and_the_receipt_contains_no_secret()
    {
        string unclaimed = await StageAsync("orphan");
        string saved = await StageAsync("header");
        string variable = await StageAsync("variable");
        string finished = await StageAsync("done");
        Pending().Committed([finished]);
        McpServerDefinition[] servers =
        [
            new McpHttpDefinition("web", new Uri("https://example.invalid/mcp"), [new SecretHeader("Authorization", saved)]),
            new McpStdioDefinition("files", @"C:\fixture.exe", Sha256Digest.Compute("fixture"u8), [],
                new Dictionary<string, string>(StringComparer.Ordinal) { ["API_KEY"] = variable }, ContainmentTier.ReadOnly),
        ];

        Assert.Equal(3, Receipts().Length);
        Assert.All(Receipts(), path =>
        {
            Assert.Equal(32, new FileInfo(path).Length);
            Assert.DoesNotContain("canary", File.ReadAllText(path), StringComparison.Ordinal);
        });
        Assert.True(await Pending(servers).RecoverAsync(Token));
        Assert.False(Has(unclaimed));
        Assert.True(Has(saved));
        Assert.True(Has(variable));
        Assert.True(Has(finished));
        Assert.Empty(Receipts());
        Assert.True(await Pending().RecoverAsync(Token));
        Assert.Equal(3, _vault.Values.Count);
    }

    [Fact]
    public async Task A_lost_registration_reply_must_not_undo_the_journal_commit()
    {
        string reference = await StageAsync("claimed");
        var server = new McpHttpDefinition("web", new Uri("https://example.invalid/mcp"), [new SecretHeader("Key", reference)]);
        var adder = new CatalogAdder(_vault, new PackageInstaller(new FakePrograms()), Pending(server));
        await adder.ForgetAsync([reference]);
        Assert.True(Has(reference));
        Assert.Empty(Receipts());
    }

    [Fact]
    public async Task Another_key_under_the_same_name_and_copied_receipts_cannot_authorize_deletion()
    {
        string changed = await StageAsync("changed");
        string copied = await StageAsync("copied");
        string other = await StageAsync("other");
        await PutAsync(changed, "canary-replacement");
        File.Copy(PathFor(other), PathFor(copied), overwrite: true);
        Assert.True(await Pending().RecoverAsync(Token));
        Assert.Equal("canary-replacement", _vault.Values["provider/" + changed]);
        Assert.True(Has(copied));
        Assert.False(Has(other));
        Assert.Empty(Receipts());
    }

    [Fact]
    public async Task When_the_journal_cannot_be_read_or_a_delete_fails_leave_the_evidence_and_try_again()
    {
        string keep = await StageAsync("retry");
        string next = await StageAsync("second");
        var broken = new CatalogPending(_folder.Path, _key, _vault, _vault, _ => throw new IOException("unavailable"));
        Assert.False(await broken.RecoverAsync(Token));
        Assert.Equal(2, _vault.Values.Count);
        Assert.Equal(2, Receipts().Length);

        _vault.RefuseDelete = keep;
        Assert.False(await Pending().RecoverAsync(Token));
        Assert.True(Has(keep));
        Assert.False(Has(next));
        Assert.Single(Receipts());
        _vault.RefuseDelete = null;
        Assert.True(await Pending().RecoverAsync(Token));
        Assert.Empty(_vault.Values);
        Assert.Empty(Receipts());
    }

    [Fact]
    public async Task A_partial_receipt_and_an_unreadable_profile_store_are_never_permission_to_delete()
    {
        string reference = await StageAsync("pending");
        string profiles = Path.Combine(_folder.Path, "providers.json");
        await File.WriteAllTextAsync(profiles, "{", Token);
        Assert.False(await Pending().RecoverAsync(Token));
        Assert.True(Has(reference));
        File.Delete(profiles);
        await File.WriteAllBytesAsync(PathFor(reference), new byte[] { 1 }, Token);
        Assert.False(await Pending().RecoverAsync(Token));
        Assert.True(Has(reference));
    }

    [Fact]
    public async Task A_stop_before_writing_any_key_and_a_second_recovery_are_harmless()
    {
        using var key = new SecretValue("canary-interrupted");
        Pending().Begin(CatalogAdder.Reference("pending", "api"), key);
        Assert.True(await Pending().RecoverAsync(Token));
        Assert.True(await Pending().RecoverAsync(Token));
        Assert.Empty(Receipts());
    }

    [Fact]
    public async Task A_stop_while_writing_the_proof_discards_only_the_staging_file()
    {
        string reference = await StageAsync("staging");
        string stage = PathFor(reference) + ".new";
        File.Move(PathFor(reference), stage);
        await File.WriteAllBytesAsync(stage, new byte[] { 42 }, Token);
        string foreign = Path.Combine(_folder.Path, "mcp-pending", "mcp-foreign.pending.new");
        await File.WriteAllTextAsync(foreign, "unrelated", Token);

        Assert.True(await Pending().RecoverAsync(Token));
        Assert.True(Has(reference));
        Assert.False(File.Exists(stage));
        Assert.Equal("unrelated", await File.ReadAllTextAsync(foreign, Token));
    }

    [Fact]
    public async Task A_collision_cannot_overwrite_a_published_receipt_or_an_in_progress_write()
    {
        string reference = await StageAsync("collision");
        using var replacement = new SecretValue("canary-other");
        string path = PathFor(reference);
        byte[] proof = await File.ReadAllBytesAsync(path, Token);
        Assert.Throws<IOException>(() => Pending().Begin(reference, replacement));
        Assert.Equal(proof, await File.ReadAllBytesAsync(path, Token));
        Assert.Single(Receipts());
        await File.WriteAllTextAsync(path + ".new", "busy", Token);
        Assert.Throws<IOException>(() => Pending().Begin(reference, replacement));
        Assert.Equal("busy", await File.ReadAllTextAsync(path + ".new", Token));
        Assert.True(await Pending().RecoverAsync(Token));
        Assert.Empty(Receipts());
        Assert.False(Has(reference));
    }

    private CatalogPending Pending(params McpServerDefinition[] servers) => new(
        _folder.Path, _key, _vault, _vault, _ => Task.FromResult<IReadOnlyList<McpServerDefinition>>(servers));

    private async Task<string> StageAsync(string server)
    {
        string reference = CatalogAdder.Reference(server, "token");
        using var key = new SecretValue("canary-credential");
        Pending().Begin(reference, key);
        _ = await _vault.SetAsync(SecretNames.ProviderKind, reference, key, Token);
        return reference;
    }

    private async Task PutAsync(string reference, string text)
    {
        using var key = new SecretValue(text);
        _ = await _vault.SetAsync(SecretNames.ProviderKind, reference, key, Token);
    }

    private bool Has(string reference) => _vault.Values.ContainsKey("provider/" + reference);

    private string[] Receipts() => Directory.GetFiles(Path.Combine(_folder.Path, "mcp-pending"));

    private string PathFor(string reference) => Path.Combine(_folder.Path, "mcp-pending", reference + ".pending");
}
