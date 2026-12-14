namespace Ag1.Host.GitHub;

/// <summary>One account AG1 Sharp's GitHub app is installed on, as GitHub listed it.</summary>
/// <param name="Id">The installation's id.</param>
/// <param name="Account">The account's login.</param>
/// <param name="Organization">Whether the account is an organisation.</param>
/// <param name="All">Whether it covers every repository of the account.</param>
/// <param name="Repositories">The repositories it covers, <c>owner/name</c>, when it covers selected ones; null when all, or not read.</param>
/// <param name="ChangePage">The page on GitHub where its repositories are chosen.</param>
/// <param name="Permissions">The permissions it was given, by name to <c>read</c> or <c>write</c>.</param>
internal sealed record GitHubInstallation(long Id, string Account, bool Organization, bool All, IReadOnlyList<string>? Repositories, string ChangePage, IReadOnlyDictionary<string, string> Permissions)
{
    /// <summary>Whether it covers <paramref name="repository"/>; null when its selection was not read.</summary>
    public bool? Covers(string repository) =>
        !repository.StartsWith(Account + "/", StringComparison.OrdinalIgnoreCase) ? false
        : All ? true
        : Repositories?.Contains(repository, StringComparer.OrdinalIgnoreCase);
}
