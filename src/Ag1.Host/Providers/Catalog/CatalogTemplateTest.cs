namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// Where a local server shows the text of its model's chat template, and the word for no reasoning to look for in the template's own
/// effort test (2026-12-04, D-P8-94): llama.cpp lists the efforts a template takes by trying fixed words, never <c>off</c>, so a
/// template that takes it says so only in its text. Read by the same read-only GET as the levels.
/// </summary>
/// <param name="Path">The endpoint.</param>
/// <param name="Field">The dotted member holding the template's text.</param>
/// <param name="Member">The template variable whose test is read, such as <c>reasoning_effort</c>.</param>
/// <param name="Word">The word for no reasoning that test must list, such as <c>off</c>.</param>
internal sealed record CatalogTemplateTest(string Path, string Field, string Member, string Word);
