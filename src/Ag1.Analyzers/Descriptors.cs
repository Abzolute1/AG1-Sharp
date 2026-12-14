using Microsoft.CodeAnalysis;

namespace Ag1.Analyzers;

/// <summary>
/// The rules of design spec §6.4, five for single-use authority and secrets, and AG1006 (revision 11) for the ban
/// of §10.3 on blocking waits outside Main. They are hygiene, not a guarantee: single use is enforced at run time by
/// the authority types and by the journal. The rules make the common ways of duplicating authority fail to compile.
/// </summary>
internal static class Descriptors
{
    private const string Authority = "Ag1.Authority";
    private const string Secrets = "Ag1.Secrets";
    private const string Concurrency = "Ag1.Concurrency";

    public static readonly DiagnosticDescriptor SingleUseTypeShape = new(
        id: "AG1001",
        title: "Single-use type shape",
        messageFormat: "'{0}' is marked [SingleUse] but {1}",
        category: Authority,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A single-use type must be a sealed class that is not a record, has only private constructors, is not cloneable and is never serialised.");

    public static readonly DiagnosticDescriptor SingleUseStored = new(
        id: "AG1002",
        title: "Single-use value stored",
        messageFormat: "A single-use '{0}' is {1}; only a [TicketCustodian] type may hold one",
        category: Authority,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A single-use value must flow straight from where it is issued to where it is consumed. Storing or capturing it creates a second way to reach it.");

    public static readonly DiagnosticDescriptor UseAfterConsume = new(
        id: "AG1003",
        title: "Use after consume",
        messageFormat: "Single-use '{0}' {1}",
        category: Authority,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "After a single-use value has been passed to a consuming call it must not be read again, and it must not be consumed where the code can run more than once.");

    public static readonly DiagnosticDescriptor SingleUseAliased = new(
        id: "AG1004",
        title: "Single-use value aliased",
        messageFormat: "Single-use '{0}' {1}",
        category: Authority,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A single-use value must have one name. A second variable, a second argument or a return after use gives the same authority to two holders.");

    public static readonly DiagnosticDescriptor BlockingWait = new(
        id: "AG1006",
        title: "Blocking wait outside Main",
        messageFormat: "'{0}' blocks the thread until a task ends; await it instead (only a Main method may block)",
        category: Concurrency,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "design spec CO-6 and §10.3: no sync-over-async. Task.Result, Task.Wait and an awaiter's GetResult are allowed only in a Main method, which nothing awaits.");

    public static readonly DiagnosticDescriptor SecretEscapes = new(
        id: "AG1005",
        title: "Secret escapes",
        messageFormat: "Secret type '{0}' {1}",
        category: Secrets,
        defaultSeverity: DiagnosticSeverity.Warning,
        isEnabledByDefault: true,
        description: "A secret must never be serialised, logged or formatted into text.");
}
