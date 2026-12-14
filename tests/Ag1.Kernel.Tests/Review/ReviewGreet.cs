using Ag1.Contracts.Events;
using Ag1.Contracts.Model;
using Ag1.Kernel.Goals;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Tools;
using static Ag1.Kernel.Tests.Support.ReviewBench;

namespace Ag1.Kernel.Tests.Reviewing;

/// <summary>The small goal and work the review tests judge (2026-12-10): a Node module with two functions, and the reviewer's calls on it.</summary>
internal static class ReviewGreet
{
    public const string Objective = "Write lib/greet.js so that greet(name) returns the greeting. Export greet and shout from lib/greet.js.";

    public const string GreetCommand = "node -e \"console.log(require('./lib/greet.js').greet('Ada'))\"";

    public const string ShoutCommand = "node -e \"console.log(require('./lib/greet.js').shout('Ada'))\"";

    public static IReadOnlyList<string> Criteria { get; } = ["greet('Ada') returns Hello, Ada!", "shout('Ada') returns HELLO, ADA!"];

    public static GoalSpec Goal => new(Objective, Criteria, GoalMode.Direct, Rigorous: true);

    public const string Module =
        "'use strict';\n" +
        "function greet(name) {\n" +
        "  return `Hello, ${name}!`;\n" +
        "}\n" +
        "function shout(name) {\n" +
        "  return greet(name).toUpperCase();\n" +
        "}\n" +
        "module.exports = { greet, shout };\n";

    /// <summary>The module with the departure a finding names: shout lowers the case.</summary>
    public static string Lowering => Module.Replace("toUpperCase", "toLowerCase", StringComparison.Ordinal);

    /// <summary>Puts <paramref name="module"/> in the workspace, and answers the reviewer's commands in order with <paramref name="outputs"/>.</summary>
    public static void Work(KernelBench bench, string module, params string[] outputs)
    {
        bench.Tools.Files["lib/greet.js"] = module;
        var queue = new Queue<string>(outputs);
        bench.Tools.On("shell", call => ScriptedToolHost.RunAsync(call, queue.Count > 0 ? queue.Dequeue() : string.Empty, exitCode: 0));
    }

    public static IReadOnlyList<ModelEvent> RunGreet() => CheckBench.Call("shell", "{\"command\":" + "\"" + System.Text.Json.JsonEncodedText.Encode(GreetCommand) + "\"" + "}");

    public static IReadOnlyList<ModelEvent> RunShout() => CheckBench.Call("shell", "{\"command\":" + "\"" + System.Text.Json.JsonEncodedText.Encode(ShoutCommand) + "\"" + "}");

    /// <summary>Five checked entries that verify against the work, each criterion among them.</summary>
    public static IReadOnlyList<string> EnoughChecked { get; } =
    [
        Entry("greet('Ada') returns Hello, Ada!", "goal", "Hello, Ada!", "command", GreetCommand),
        Entry("Export greet and shout from lib/greet.js", "goal", "module.exports = { greet, shout };", "lib/greet.js:8"),
        Entry("greet(name) returns the greeting", "goal", "return `Hello, ${name}!`;", "lib/greet.js:3"),
        Entry("Export greet and shout", "goal", "function shout(name) {", "lib/greet.js:7"),
        Entry("Write lib/greet.js", "goal", "'use strict';", "./lib/greet.js:1"),
    ];

    /// <summary>The finding the work deserves: shout lowers the case where the goal raises it.</summary>
    public static string Lowered { get; } =
        Entry("shout('Ada') returns HELLO, ADA!", "goal", "hello, ada!", "command", ShoutCommand, "shout lowers the case of the greeting instead of raising it.");

    /// <summary>The criterion of shout, checked by running it.</summary>
    public static string ShoutChecked { get; } =
        Entry("shout('Ada') returns HELLO, ADA!", "goal", "HELLO, ADA!", "command", ShoutCommand);
}
