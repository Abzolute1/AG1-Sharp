namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// Where a local server shows the text of its model's chat template, whose own membership test of one variable lists the levels the
/// model takes (2026-12-10): for a server that lists no level of its own though its template's effort test does. The words are those
/// <see cref="TemplateTest.Words"/> gives.
/// </summary>
/// <param name="Path">The endpoint.</param>
/// <param name="Field">The dotted member holding the template's text.</param>
/// <param name="Member">The template variable whose test is read, such as <c>reasoning_effort</c>.</param>
internal sealed record CatalogTemplateLevels(string Path, string Field, string Member);
