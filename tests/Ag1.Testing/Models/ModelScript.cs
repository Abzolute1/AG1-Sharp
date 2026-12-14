using Ag1.Contracts.Model;

namespace Ag1.Testing.Models;

/// <summary>Short ways to write what a scripted model answers.</summary>
public static class ModelScript
{
    /// <summary>A response that says <paramref name="text"/> and ends the turn.</summary>
    public static IReadOnlyList<ModelEvent> Say(string text) =>
        [new TextDelta(text), new Usage(Input: 100, Output: 10), new Stop(StopReason.EndTurn)];

    /// <summary>A response that calls tools, each given as id, name and its arguments as JSON text.</summary>
    public static IReadOnlyList<ModelEvent> Call(params (string Id, string Name, string Arguments)[] calls)
    {
        var events = new List<ModelEvent>();
        foreach ((string id, string name, string arguments) in calls)
        {
            // The arguments arrive in two pieces, as a provider would stream them.
            int half = arguments.Length / 2;
            events.Add(new ToolCallStart(id, name));
            events.Add(new ToolCallArgsDelta(id, arguments[..half]));
            events.Add(new ToolCallArgsDelta(id, arguments[half..]));
            events.Add(new ToolCallEnd(id));
        }

        events.Add(new Usage(Input: 100, Output: 20));
        events.Add(new Stop(StopReason.ToolUse));
        return events;
    }

    /// <summary>A response that ends for <paramref name="reason"/> after saying <paramref name="text"/>.</summary>
    public static IReadOnlyList<ModelEvent> End(StopReason reason, string text = "") =>
        text.Length == 0 ? [new Stop(reason)] : [new TextDelta(text), new Stop(reason)];
}
