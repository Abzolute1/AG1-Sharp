using Ag1.Kernel.Skills;

namespace Ag1.Kernel.Tests.Skills;

/// <summary>
/// The matcher's corpus (skills of 2026-12-10): ten skills written as published skills are, and forty requests an owner might send, each
/// with the skill it is for or none. Twenty-eight are for a skill, twelve for none. A request is worded as a person would, not to hit the
/// skill's words; the expected answers were written before the matcher was run on them.
/// </summary>
internal static class SkillCorpus
{
    /// <summary>The skills.</summary>
    public static readonly IReadOnlyList<SkillListing> Skills =
    [
        new("release-notes", "Writes release notes from the commits since the last tag, grouped by kind. Use when the user asks for release notes, a changelog entry or a summary of what changed in a release.", "sha256:01"),
        new("pdf-forms", "Fills in and reads PDF forms: lists the fields, fills them from data and flattens the result. Use when the user mentions a PDF form, its fields or filling a PDF.", "sha256:02"),
        new("sql-migrations", "Writes database migrations for schema changes: adds tables, columns and indexes with a matching rollback. Use when the user asks to change the database schema or add a migration.", "sha256:03"),
        new("api-docs", "Documents an HTTP API from its routes: endpoints, parameters, responses and examples in OpenAPI form. Use when the user asks for API documentation or an OpenAPI spec.", "sha256:04"),
        new("commit-messages", "Writes a commit message from the staged diff in the team's style: a short subject line and a body that says why. Use when the user asks for a commit message.", "sha256:05"),
        new("test-writer", "Writes unit tests for a function or class, covering edge cases and failures, in the project's test framework. Use when the user asks for unit tests or more test coverage.", "sha256:06"),
        new("accessibility-review", "Reviews a web page or component for accessibility: contrast, labels, keyboard use and screen readers, against WCAG. Use when the user asks about accessibility or a11y.", "sha256:07"),
        new("dependency-upgrade", "Upgrades a project's dependencies: finds outdated packages, reads their breaking changes and updates the lock file. Use when the user asks to update or upgrade packages or dependencies.", "sha256:08"),
        new("incident-report", "Writes an incident report or postmortem from a timeline of events: impact, root cause, follow-up actions. Use when the user asks for a postmortem or an incident write-up.", "sha256:09"),
        new("spreadsheet-cleanup", "Cleans tabular data in CSV or Excel files: fixes headers, removes duplicate rows, normalises dates and numbers. Use when the user asks to clean a spreadsheet or CSV.", "sha256:10"),
    ];

    /// <summary>The requests and the skill each is for; null for none.</summary>
    public static readonly IReadOnlyList<(string Request, string? Expected)> Requests =
    [
        ("Draft the release notes for version 2.4 from the commits since the last tag.", "release-notes"),
        ("What changed between v1.2 and v1.3? Put it in the changelog.", "release-notes"),
        ("Fill in the tax PDF form with the values in data.json.", "pdf-forms"),
        ("Which fields does this PDF have?", "pdf-forms"),
        ("Add a migration that adds an email column to the users table.", "sql-migrations"),
        ("We need an index on orders.created_at; write the database migration and its rollback.", "sql-migrations"),
        ("Generate OpenAPI documentation for the routes in server.py.", "api-docs"),
        ("Document the HTTP endpoints of the billing API with examples.", "api-docs"),
        ("Write a commit message for the staged diff.", "commit-messages"),
        ("Give me a good commit subject line for these staged changes.", "commit-messages"),
        ("Add unit tests for the parse_date function, including edge cases.", "test-writer"),
        ("Our test coverage of the cart module is low; write more unit tests.", "test-writer"),
        ("Is the signup page usable with a screen reader?", "accessibility-review"),
        ("Check the contrast and keyboard navigation of the menu component against WCAG.", "accessibility-review"),
        ("Upgrade the outdated npm packages and update the lock file.", "dependency-upgrade"),
        ("Which of our dependencies have breaking changes in their latest versions?", "dependency-upgrade"),
        ("Write a postmortem for yesterday's outage with the root cause and follow-up actions.", "incident-report"),
        ("Turn this timeline of events into an incident report.", "incident-report"),
        ("Clean up customers.csv: remove duplicate rows and fix the headers.", "spreadsheet-cleanup"),
        ("The dates in the Excel sheet are in three formats; normalise them.", "spreadsheet-cleanup"),
        ("Summarise what changed in this release for the announcement.", "release-notes"),
        ("Read the form fields out of application.pdf.", "pdf-forms"),
        ("Add a rollback to the schema migration I wrote yesterday.", "sql-migrations"),
        ("Produce an OpenAPI spec for our REST API.", "api-docs"),
        ("Bump all dependencies to their latest major versions.", "dependency-upgrade"),
        ("Find the duplicate rows in the CSV export.", "spreadsheet-cleanup"),
        ("Write tests that cover the failure cases of the uploader class.", "test-writer"),
        ("Review the modal dialog for a11y issues.", "accessibility-review"),
        ("Fix the null reference exception in OrderService.cs.", null),
        ("Rename the variable tmp to buffer across the project.", null),
        ("Why is the build slow on Windows?", null),
        ("Explain how the cache invalidation works in this module.", null),
        ("Refactor the login controller into smaller methods.", null),
        ("What does this regular expression match?", null),
        ("Set up a GitHub Actions workflow that runs the linter.", null),
        ("Translate the README into German.", null),
        ("Delete the unused images in the assets folder.", null),
        ("How many lines of code does the repository have?", null),
        ("Make the button blue and move it to the right.", null),
        ("Profile the startup time and tell me what is slow.", null),
    ];
}
