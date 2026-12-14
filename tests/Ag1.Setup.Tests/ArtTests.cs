using Ag1.Setup.Art;

namespace Ag1.Setup.Tests;

/// <summary>
/// The four candidates for the setup window's art: each the same picture every time from the same seed, within its panel, drawn in every
/// strength of ink, and each clearly its own drawing.
/// </summary>
public sealed class ArtTests
{
    public static TheoryData<string> Kinds() => [.. Enum.GetNames<ArtKind>()];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_candidate_draws_the_same_picture_from_the_same_seed_and_another_from_another(string name)
    {
        ArtKind kind = Enum.Parse<ArtKind>(name);
        ArtDrawing once = ArtDrawing.Draw(kind, 320, 580);
        ArtDrawing again = ArtDrawing.Draw(kind, 320, 580);
        ArtDrawing other = ArtDrawing.Draw(kind, 320, 580, seed: ArtDrawing.Seed + 1);

        Assert.Equal(once.Digest(), again.Digest());
        Assert.NotEqual(once.Digest(), other.Digest());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_candidate_stays_within_its_panel_and_uses_every_strength(string name)
    {
        ArtKind kind = Enum.Parse<ArtKind>(name);
        foreach ((float width, float height) in new[] { (320f, 580f), (480f, 870f) })
        {
            ArtDrawing drawing = ArtDrawing.Draw(kind, width, height);

            Assert.True(drawing.Within(1), $"{kind} draws outside its {width} by {height} panel.");
            Assert.InRange(drawing.Strokes.Count, 20, 20_000);
            Assert.All(drawing.Strokes, static stroke => Assert.True(stroke.Points.Length >= 2));
            for (int tier = 0; tier < ArtDrawing.Tiers; tier++)
            {
                Assert.NotEmpty(drawing.OfTier(tier));
            }
        }
    }

    [Fact]
    public void The_four_candidates_are_different_drawings()
    {
        ulong[] digests = [.. Enum.GetValues<ArtKind>().Select(static kind => ArtDrawing.Draw(kind, 320, 580).Digest())];

        Assert.Equal(4, digests.Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void A_slow_phase_moves_the_drawing_only_a_little(string name)
    {
        ArtKind kind = Enum.Parse<ArtKind>(name);
        ArtDrawing still = ArtDrawing.Draw(kind, 320, 580);
        ArtDrawing moved = ArtDrawing.Draw(kind, 320, 580, phase: 0.01);

        Assert.True(moved.Within(1));
        Assert.InRange(moved.Strokes.Count, still.Strokes.Count / 2, still.Strokes.Count * 2);
    }
}
