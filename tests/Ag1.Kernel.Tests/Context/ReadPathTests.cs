using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Ag1.Contracts;
using Ag1.Contracts.Model;
using Ag1.Contracts.Tools;
using Ag1.Kernel.Context;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Context.Recorded;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Turns;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// Design spec §7.12.5 CV-8, AC-4.33: nothing that reads a recorded conversation words anything. The code
/// that loads a session's history, puts a request together again or reads an artifact is followed call by
/// call through the kernel's compiled code, and it reaches no renderer: not the tool catalog's rendering of a
/// receipt, not the envelope, not a stub, a salient line, a marker or the tail, and nothing that is marked as
/// display for a person. The places that do word a message are a fixed list, so a new one is a deliberate act.
/// </summary>
public sealed class ReadPathTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static readonly Assembly Kernel = typeof(SessionActor).Assembly;

    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(static field => (OpCode)field.GetValue(null)!)
        .ToDictionary(static code => code.Value);

    /// <summary>The types that word a message for the model, whole.</summary>
    private static readonly Type[] Renderers =
    [
        typeof(IFormRenderer), typeof(FormRenderer), typeof(Projector), typeof(StubText), typeof(SalientLines), typeof(Envelope), typeof(ContextTail),
        typeof(ToolResultResolver), typeof(ResponseReader),
    ];

    private static bool IsRenderer(MethodBase method) =>
        Renderers.Contains(Outermost(method.DeclaringType!))
        || (method.DeclaringType == typeof(IToolCatalog) && method.Name is nameof(IToolCatalog.Render) or nameof(IToolCatalog.SourceOf))
        || (method.DeclaringType == typeof(Markers) && method.Name is nameof(Markers.CatalogText) or nameof(Markers.CustodyText))
        || method.GetCustomAttribute<DisplayOnlyAttribute>() is not null;

    [Fact]
    public void Nothing_that_reads_a_recorded_conversation_reaches_a_renderer()
    {
        MethodBase[] roots =
        [
            .. Kernel.GetTypes().Where(static type => string.Equals(type.Namespace, typeof(RecordedHistory).Namespace, StringComparison.Ordinal)).SelectMany(Methods),
            typeof(ContextAssembler).GetMethod(nameof(ContextAssembler.Load), Declared)!,
        ];
        Dictionary<MethodBase, MethodBase?> reached = Reach(roots);

        string[] found = [.. reached.Keys.Where(IsRenderer).Select(method => Path(reached, method))];
        Assert.True(found.Length == 0, "the read path reaches a renderer:\n" + string.Join('\n', found));

        // The walk is a real one: it starts at the four ways in and follows them through their state machines to the decoder.
        Assert.Contains(roots, static method => method.DeclaringType == typeof(RecordedHistory) && string.Equals(method.Name, nameof(RecordedHistory.LoadAsync), StringComparison.Ordinal));
        Assert.Contains(roots, static method => method.DeclaringType == typeof(ContextReplay) && string.Equals(method.Name, nameof(ContextReplay.ReplayAsync), StringComparison.Ordinal));
        Assert.Contains(roots, static method => method.DeclaringType == typeof(ArtifactContent) && string.Equals(method.Name, nameof(ArtifactContent.ReadAsync), StringComparison.Ordinal));
        Assert.Contains(reached.Keys, static method => method.DeclaringType == typeof(ModelCodec) && string.Equals(method.Name, nameof(ModelCodec.DecodeMessage), StringComparison.Ordinal));
        Assert.Contains(reached.Keys, static method => method.DeclaringType == typeof(ReceiptStore) && string.Equals(method.Name, nameof(ReceiptStore.ReadAsync), StringComparison.Ordinal));
        Assert.True(reached.Count > 40, $"only {reached.Count} methods were reached");
    }

    [Fact]
    public void The_walk_finds_a_renderer_where_one_is_reached()
    {
        // The same walk from the code that writes: it must find what the read path must not.
        Dictionary<MethodBase, MethodBase?> reached = Reach([.. Methods(typeof(HistoryBuilder)), .. Methods(typeof(TurnRunner))]);

        Assert.Contains(reached.Keys, static method => method.DeclaringType == typeof(ToolResultResolver) && string.Equals(method.Name, nameof(ToolResultResolver.ResolveAsync), StringComparison.Ordinal));
        Assert.Contains(reached.Keys, static method => method.DeclaringType == typeof(IFormRenderer) && string.Equals(method.Name, nameof(IFormRenderer.Answer), StringComparison.Ordinal));
        Assert.Contains(reached.Keys, static method => method.DeclaringType == typeof(IFormRenderer) && string.Equals(method.Name, nameof(IFormRenderer.Result), StringComparison.Ordinal));
        Assert.Contains(reached.Keys, static method => method.GetCustomAttribute<DisplayOnlyAttribute>() is not null);
    }

    [Fact]
    public void A_message_is_worded_in_a_fixed_list_of_places()
    {
        // A subagent's narrowed catalog forwards the resolver's call to the catalog it narrows, and words nothing (plan revision 52, T3);
        // so does a session's offered catalog, which holds the MCP tools back while it has no MCP servers (plan revision 112, C11). A file
        // attached to a prompt carries read's data, which is worded as the read result it is where the prompt becomes a message (2026-12-03).
        // A reviewer's catalog forwards to its session's catalog, or to the verdict's own, and words nothing (2026-12-10).
        Assert.Equal(["AttachedFiles", "ChildCatalog", "OfferedCatalog", "ReviewCatalog", "ToolResultResolver"], Callers(static method => method.DeclaringType == typeof(IToolCatalog) && method.Name is nameof(IToolCatalog.Render) or nameof(IToolCatalog.SourceOf)));
        // The compactor asks the renderer for a summary request's instruction and reads its answer (plan revision 48, C7). A
        // turn's answer is read where its request is sent and retried, which moved out of the turn's runner (plan revision 64, C3).
        // A compile's markers are worded where they are kept as the ladder goes (audit 2026-12-02, V12, V16): once for each marker made. A
        // summary request reads its answer where it is asked, and gives the archives its input names as data (V14, X4). A decision
        // offer's request is worded and read where it is asked, after the turn's answer, as a summary's is (2026-12-10).
        Assert.Equal(["CompactionView", "Compactor", "ContextAssembler", "ContextCompiler", "DecisionOffer", "FormStore", "HistoryBuilder", "MarkerBook", "Markers", "ModelExchange", "SummaryAsker", "SummaryInput"], Callers(static method => method.DeclaringType == typeof(IFormRenderer)));
        Assert.Equal(["FormRenderer"], Callers(static method => method.DeclaringType == typeof(Projector) && string.Equals(method.Name, nameof(Projector.Reduce), StringComparison.Ordinal)));
        Assert.Equal(["AttachedFiles", "FormRenderer", "Projector"], Callers(static method => method.DeclaringType == typeof(Envelope) && string.Equals(method.Name, nameof(Envelope.Wrap), StringComparison.Ordinal)));
        Assert.Equal(["Projector"], Callers(static method => method.DeclaringType == typeof(StubText) && string.Equals(method.Name, nameof(StubText.For), StringComparison.Ordinal)));
        Assert.Equal(["StubText"], Callers(static method => method.DeclaringType == typeof(SalientLines)));
        Assert.Equal(["FormRenderer"], Callers(static method => method.DeclaringType == typeof(ContextTail) && string.Equals(method.Name, nameof(ContextTail.Render), StringComparison.Ordinal)));
        Assert.Equal(["FormRenderer"], Callers(static method => method.DeclaringType == typeof(ResponseReader) && string.Equals(method.Name, nameof(ResponseReader.Read), StringComparison.Ordinal)));
        // A subagent's run builds its child's resolver, as a session's actor builds its own (plan revision 52, T2); the lookup of the
        // changes a restart interrupted moved out of the actor into InterruptedChanges (audit 2026-12-02, part 6); an answer's calls are
        // answered where they run, which moved out of the turn's runner with parallel steps (parallel subagents of 2026-12-03); a review builds
        // its reviewer's, as a subagent's run does (2026-12-10).
        Assert.Equal(["AnswerRun", "ChildRun", "HistoryBuilder", "InterruptedChanges", "ReviewRun", "SessionActor"], Callers(static method => method.DeclaringType == typeof(ToolResultResolver)));
    }

    [Fact]
    public void What_is_for_a_person_to_look_at_is_marked_and_never_called_where_context_is_made()
    {
        MethodBase[] display = [.. new[] { Kernel, typeof(IToolCatalog).Assembly }.SelectMany(static assembly => assembly.GetTypes()).SelectMany(Methods).Where(static method => method.GetCustomAttribute<DisplayOnlyAttribute>() is not null)];

        Assert.Equal(
            ["AnswerCalls.Purpose", "AnswerCalls.Summarise", "IToolCatalog.Describe", "ModelCodec.Describe"],
            display.Select(static method => $"{method.DeclaringType!.Name}.{method.Name}").Order(StringComparer.Ordinal),
            StringComparer.Ordinal);

        // No type of the context namespaces, where every message is made, stored and read, calls one.
        string[] callers = Callers(static method => method.GetCustomAttribute<DisplayOnlyAttribute>() is not null);
        Assert.DoesNotContain(callers, static caller => Kernel.GetTypes().Any(type => string.Equals(type.Name, caller, StringComparison.Ordinal) && type.Namespace!.StartsWith(typeof(ContextAssembler).Namespace!, StringComparison.Ordinal)));
    }

    /// <summary>The outermost types of the kernel whose code calls a method that <paramref name="target"/> picks, other than the type that declares it.</summary>
    private static string[] Callers(Func<MethodBase, bool> target) =>
    [
        .. Kernel.GetTypes()
            .SelectMany(Methods)
            .Where(method => Targets(method).Any(called => target(called) && Outermost(called.DeclaringType!) != Outermost(method.DeclaringType!)))
            .Select(static method => Outermost(method.DeclaringType!).Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Every method that can be reached from <paramref name="roots"/> through the kernel's code, each with the method it was reached from.</summary>
    private static Dictionary<MethodBase, MethodBase?> Reach(IEnumerable<MethodBase> roots)
    {
        var reached = new Dictionary<MethodBase, MethodBase?>();
        var queue = new Queue<MethodBase>();
        foreach (MethodBase root in roots)
        {
            if (reached.TryAdd(root, null))
            {
                queue.Enqueue(root);
            }
        }

        while (queue.Count > 0)
        {
            MethodBase method = queue.Dequeue();
            foreach (MethodBase called in Targets(method))
            {
                // A call out of the kernel is seen and not followed; a renderer is seen and not followed either.
                if (reached.TryAdd(called, method) && called.Module.Assembly == Kernel && !IsRenderer(called))
                {
                    queue.Enqueue(called);
                }
            }
        }

        return reached;
    }

    /// <summary>
    /// What a method's code calls, constructs or takes the address of, and the state machine the compiler made
    /// of it when it is asynchronous or an iterator.
    /// </summary>
    private static IEnumerable<MethodBase> Targets(MethodBase method)
    {
        if (method.GetCustomAttribute<StateMachineAttribute>() is { } machine)
        {
            foreach (MethodBase step in Methods(machine.StateMachineType))
            {
                yield return step;
            }
        }

        if (method.GetMethodBody()?.GetILAsByteArray() is not { } code)
        {
            yield break;
        }

        int at = 0;
        while (at < code.Length)
        {
            OpCode instruction = Codes[code[at] == 0xFE ? unchecked((short)(0xFE00 | code[at + 1])) : code[at]];
            at += instruction.Size;
            int operand = instruction.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + (4 * BitConverter.ToInt32(code, at)),
                _ => 4,
            };
            if (instruction.OperandType is OperandType.InlineMethod or OperandType.InlineTok && Resolve(method, BitConverter.ToInt32(code, at)) is { } called)
            {
                yield return called is MethodInfo { IsGenericMethod: true } generic ? generic.GetGenericMethodDefinition() : called;
            }

            at += operand;
        }
    }

    private static IEnumerable<MethodBase> Methods(Type type) =>
        type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)).Concat(type.GetNestedTypes(Declared).SelectMany(Methods));

    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    private static string Path(Dictionary<MethodBase, MethodBase?> reached, MethodBase method)
    {
        var steps = new List<string>();
        for (MethodBase? at = method; at is not null; at = reached[at])
        {
            steps.Add($"{at.DeclaringType!.Name}.{at.Name}");
        }

        steps.Reverse();
        return string.Join(" -> ", steps);
    }

    private static MethodBase? Resolve(MethodBase method, int token)
    {
        try
        {
            return method.Module.ResolveMethod(
                token,
                method.DeclaringType is { IsGenericType: true } declaring ? declaring.GetGenericArguments() : null,
                method.IsGenericMethod ? method.GetGenericArguments() : null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
