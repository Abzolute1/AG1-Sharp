namespace Ag1.Host.Providers.Catalog;

/// <summary>
/// How a program that answers a kind's paths is told apart from the kind (2026-12-10): the text at a member of one of the kind's own
/// answers begins with a fixed prefix, compared ordinally. Read by a GET the kind is already sent.
/// </summary>
/// <param name="Path">The endpoint.</param>
/// <param name="Field">The dotted member holding the text.</param>
/// <param name="Prefix">What the text begins with, such as <c>Strata </c>.</param>
internal sealed record CatalogIdentity(string Path, string Field, string Prefix);
