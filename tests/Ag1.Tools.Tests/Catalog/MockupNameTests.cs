using System.Text;
using System.Text.Json;
using Ag1.Contracts.Tools;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>
/// A mockup name the rule refuses becomes its slug (dev run of 2026-12-10: "Settings — compact" was refused, and the description has no
/// room for the rule); a call without a title keeps the name as written as its title; a name that obeys the rule is never touched.
/// </summary>
public sealed class MockupNameTests
{
    private static readonly ToolCatalog Catalog = ToolCatalog.CreateDefault();

    [Theory]
    [InlineData("Settings — compact", "settings-compact")]
    [InlineData("  Café Crème  ", "cafe-creme")]
    [InlineData("Pricing B", "pricing-b")]
    [InlineData("a/b\\c", "a-b-c")]
    [InlineData("Ünïcödé 2", "unicode-2")]
    [InlineData("Home", "home")]
    [InlineData("Straße Œuvre", "strasse-oeuvre")]
    [InlineData("Łódź × Kraków", "lodz-krakow")]
    [InlineData("Ĳssel", "ijssel")]
    [InlineData("Café page", "cafe-page")]
    [InlineData("A very long mockup name that goes past forty characters", "a-very-long-mockup-name-that-goes-past-f")]
    [InlineData("A very long mockup name that goes pastx forty", "a-very-long-mockup-name-that-goes-pastx")]
    public void A_name_the_rule_refuses_becomes_its_slug_and_titles_the_mockup(string name, string slug)
    {
        JsonElement prepared = Prepare(Call(name));

        Assert.Equal(slug, prepared.GetProperty("name").GetString());
        Assert.Equal(name.Trim(), prepared.GetProperty("title").GetString());
    }

    [Fact]
    public void A_rewritten_name_leaves_a_given_title_alone()
    {
        JsonElement prepared = Prepare("""{"name":"Settings — compact","html":"<p/>","title":"Compact settings"}""");

        Assert.Equal(("settings-compact", "Compact settings"), (prepared.GetProperty("name").GetString(), prepared.GetProperty("title").GetString()));
    }

    [Fact]
    public void A_title_made_of_a_long_name_is_cut_to_a_title_s_length()
    {
        string name = new string('x', 100) + " " + new string('y', 100);

        JsonElement prepared = Prepare(Call(name));

        Assert.Equal(new string('x', 40), prepared.GetProperty("name").GetString());
        Assert.Equal(name[..120], prepared.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("""{"name":"home","html":"<p/>"}""")]
    [InlineData("""{"name":"pricing-b","html":"<p/>","title":"Pricing — B","width":800}""")]
    [InlineData("""{"html":"<h1>x</h1>","name":"a1-","height":300}""")]
    public void A_name_that_obeys_the_rule_keeps_the_call_byte_for_byte(string arguments)
    {
        Assert.True(Catalog.TryPrepare("mockup", Json(arguments), out PreparedToolCall? call, out _));

        Assert.Equal(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(arguments)), call.ArgsCanonical.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("—")]
    [InlineData("設定")]
    [InlineData(" - ")]
    public void A_name_with_no_latin_letter_or_digit_is_refused_as_before(string name)
    {
        Assert.False(Catalog.TryPrepare("mockup", Json(Call(name)), out _, out ToolFailure? failure));

        Assert.Equal(ErrorCodes.ToolArgumentsInvalid.Value, failure.Code);
        Assert.Contains("$/name: a mockup's name is 1 to 40 characters of a-z, 0-9 and -", failure.Message, StringComparison.Ordinal);
    }

    private static JsonElement Prepare(string arguments)
    {
        Assert.True(Catalog.TryPrepare("mockup", Json(arguments), out PreparedToolCall? call, out ToolFailure? failure), failure?.Message);
        using JsonDocument prepared = JsonDocument.Parse(call.ArgsCanonical);
        return prepared.RootElement.Clone();
    }

    /// <summary>A mockup call with <paramref name="name"/> and a small fragment, as JSON text.</summary>
    private static string Call(string name)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("name", name);
            writer.WriteString("html", "<p/>");
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static JsonElement Json(string text)
    {
        using JsonDocument document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }
}
