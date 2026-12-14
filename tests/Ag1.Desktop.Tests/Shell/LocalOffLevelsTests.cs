using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Shell;

namespace Ag1.Desktop.Tests.Shell;

/// <summary>
/// Qwen 4 on llama.cpp (2026-12-04, D-P8-94): the levels the Host states for it, its template's Off first, are the effort slider's
/// stops in that order with the catalog's labels, and a session with no choice of its own stands at High.
/// </summary>
public sealed class LocalOffLevelsTests
{
    [Fact]
    public void Off_low_high_and_extra_high_are_offered_lowest_first_with_the_catalogs_labels()
    {
        // What model.list states for it (OffInTemplateTests in the Host's tests asserts the same body).
        var reasoning = new ModelReasoningBody(ProviderWords.Effort, [new("none", "Off"), new("low", "Low"), new("high", "High"), new("xhigh", "Extra high")], Controllable: true);

        ReasoningLevels levels = ReasoningLevels.Of(reasoning);

        Assert.Equal(ReasoningKind.Levels, levels.Kind);
        Assert.Equal(["none", "low", "high", "xhigh"], levels.Levels.Select(static level => level.Key), StringComparer.Ordinal);
        Assert.Equal(["Off", "Low", "High", "Extra high"], levels.Levels.Select(static level => level.Label), StringComparer.Ordinal);
        Assert.Equal(2, levels.IndexOf("high"));
    }
}
