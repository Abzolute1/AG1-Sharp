namespace Ag1.Journal.Storage;

/// <summary>The prepared statements for every table of one journal connection.</summary>
internal sealed class JournalTables : IDisposable
{
    public JournalTables(JournalDatabase database, JournalPaths? paths = null)
    {
        Database = database;
        Events = new EventTable(database);
        Epochs = new EpochTable(database);
        Sessions = new SessionTable(database);
        Operations = new OperationTable(database);
        Approvals = new ApprovalTable(database);
        Tickets = new TicketTable(database);
        Blobs = new BlobTable(database);
        Secrets = new SecretTable(database);
        Mcp = new McpTables(database);
        WorkspaceGrants = new WorkspaceGrantTable(database);
        ToolchainGrants = new ToolchainGrantTable(database);
        Turns = new TurnTable(database);
        Policy = new PolicyTable(database);
        Artifacts = new ArtifactTable(database);
        Ledger = new LedgerTable(database);
        Egress = new EgressTable(database);
        TaskEntries = new TaskEntryTable(database);
        TodoItems = new TodoTable(database);
        Focus = new FocusTable(database);
        References = new ReferenceQueries(database);
        Episodes = new EpisodeTable(database);
        Leases = new LeaseTable(database);
        Memory = new MemoryTable(database);
        Receipts = new ReceiptTable(database);
        Jobs = new JobTable(database);
        Goals = new GoalTable(database);
        Plans = new PlanTable(database);
        PlanRevisions = new PlanRevisionTables(database);
        Budget = new BudgetTable(database);
        Guard = new GuardTable(database);
        Subagents = new SubagentTable(database);
        Compactions = new CompactionTable(database);
        Usage = new UsageTable(database);
        Streams = new StreamQueries(database);
        Messages = new MessageQueries(Streams, paths);
    }

    public JournalDatabase Database { get; }

    public EventTable Events { get; }

    public EpochTable Epochs { get; }

    public SessionTable Sessions { get; }

    public OperationTable Operations { get; }

    public ApprovalTable Approvals { get; }

    public TicketTable Tickets { get; }

    public BlobTable Blobs { get; }

    /// <summary>The vault's large values, as ciphertext (schema 8, C35).</summary>
    public SecretTable Secrets { get; }

    /// <summary>The MCP servers and their tools (journal schema 9).</summary>
    public McpTables Mcp { get; }

    public WorkspaceGrantTable WorkspaceGrants { get; }

    public ToolchainGrantTable ToolchainGrants { get; }

    public TurnTable Turns { get; }

    public PolicyTable Policy { get; }

    public ArtifactTable Artifacts { get; }

    public LedgerTable Ledger { get; }

    public EgressTable Egress { get; }

    public TaskEntryTable TaskEntries { get; }

    public TodoTable TodoItems { get; }

    public FocusTable Focus { get; }

    public ReferenceQueries References { get; }

    public EpisodeTable Episodes { get; }

    public LeaseTable Leases { get; }

    public MemoryTable Memory { get; }

    public ReceiptTable Receipts { get; }

    public JobTable Jobs { get; }

    public GoalTable Goals { get; }

    public PlanTable Plans { get; }

    /// <summary>The goals whose plans are accepted by rule, and the revisions of accepted plans (schema 16).</summary>
    public PlanRevisionTables PlanRevisions { get; }

    public BudgetTable Budget { get; }

    public GuardTable Guard { get; }

    public SubagentTable Subagents { get; }

    public CompactionTable Compactions { get; }

    /// <summary>The cost meter's sums per day, session, provider, model and currency (schema 11).</summary>
    public UsageTable Usage { get; }

    /// <summary>Every session for <c>session.list</c>, and a stream's events of given types only (audit J3, J7, J13).</summary>
    public StreamQueries Streams { get; }

    /// <summary>The recorded messages of a session, read from their stored content when this connection can reach the blobs.</summary>
    public MessageQueries Messages { get; }

    public void Dispose()
    {
        Events.Dispose();
        Epochs.Dispose();
        Sessions.Dispose();
        Operations.Dispose();
        Approvals.Dispose();
        Tickets.Dispose();
        Blobs.Dispose();
        Secrets.Dispose();
        Mcp.Dispose();
        WorkspaceGrants.Dispose();
        ToolchainGrants.Dispose();
        Turns.Dispose();
        Policy.Dispose();
        Artifacts.Dispose();
        Ledger.Dispose();
        Egress.Dispose();
        TaskEntries.Dispose();
        TodoItems.Dispose();
        Focus.Dispose();
        References.Dispose();
        Episodes.Dispose();
        Leases.Dispose();
        Memory.Dispose();
        Receipts.Dispose();
        Jobs.Dispose();
        Goals.Dispose();
        Plans.Dispose();
        PlanRevisions.Dispose();
        Budget.Dispose();
        Guard.Dispose();
        Subagents.Dispose();
        Compactions.Dispose();
        Usage.Dispose();
        Streams.Dispose();
    }
}
