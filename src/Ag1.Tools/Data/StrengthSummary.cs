using System.Text.Json.Serialization;

namespace Ag1.Tools.Data;

/// <summary>
/// What a strength check measured (2026-12-10, the rigorous goal): how many of its changes the tests caught, how many were measured, how
/// many places a change could be drawn from, and each change the tests did not notice; where they were drawn from and why nothing, or not
/// every drawn change, was measured.
/// </summary>
/// <param name="Caught">How many changes made the tests fail, or run past their time.</param>
/// <param name="Changes">How many changes were measured.</param>
/// <param name="Sites">How many places a change could be drawn from.</param>
/// <param name="Survivors">The changes the tests did not notice, ordered by path and line.</param>
/// <param name="Files">How many source files the changes could be drawn from.</param>
/// <param name="GoalFiles">How many of those the goal's own writes changed, which the changes were drawn from; 0 when they were drawn from all.</param>
/// <param name="Seed">The digest the draw was seeded from: the same sources and tests draw the same changes.</param>
/// <param name="UnchangedMs">How long the tests ran in the unchanged copy; absent when they did not pass there.</param>
/// <param name="Problem">Why nothing, or not every drawn change, was measured; absent when all were.</param>
public sealed record StrengthSummary(
    int Caught,
    int Changes,
    int Sites,
    IReadOnlyList<StrengthChangeData> Survivors,
    int Files,
    int GoalFiles,
    string Seed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? UnchangedMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Problem = null);
