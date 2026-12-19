namespace Ag1.Domain.Errors;

/// <summary>
/// The catalogue of error codes. A code never changes meaning and is never reused; later phases append.
/// </summary>
public static class ErrorCodes
{
    // General.
    public static readonly ErrorCode Unspecified = new("AG1-GEN-001", ErrorClass.Bug);

    // Malformed values (identifiers, digests, stream ids, timestamps).
    public static readonly ErrorCode IdMalformed = new("AG1-VAL-001", ErrorClass.Validation);
    public static readonly ErrorCode DigestMalformed = new("AG1-VAL-002", ErrorClass.Validation);
    public static readonly ErrorCode StreamIdMalformed = new("AG1-VAL-003", ErrorClass.Validation);
    public static readonly ErrorCode TimestampMalformed = new("AG1-VAL-004", ErrorClass.Validation);
    public static readonly ErrorCode TextMalformed = new("AG1-VAL-005", ErrorClass.Validation);

    // Canonical JSON (AG1-CJ1), one code per rejection reason.
    public static readonly ErrorCode CanonicalTooLarge = new("AG1-CJ-001", ErrorClass.Validation);
    public static readonly ErrorCode CanonicalByteOrderMark = new("AG1-CJ-002", ErrorClass.Validation);
    public static readonly ErrorCode CanonicalInvalidUtf8 = new("AG1-CJ-003", ErrorClass.Validation);
    public static readonly ErrorCode CanonicalInvalidJson = new("AG1-CJ-004", ErrorClass.Validation);
    public static readonly ErrorCode CanonicalTooDeep = new("AG1-CJ-005", ErrorClass.Validation);
    public static readonly ErrorCode CanonicalDuplicateMember = new("AG1-CJ-006", ErrorClass.Validation);
    public static readonly ErrorCode CanonicalUnpairedSurrogate = new("AG1-CJ-007", ErrorClass.Validation);

    // Single-use authority: tickets.
    public static readonly ErrorCode TicketAlreadyConsumed = new("AG1-AUT-001", ErrorClass.Policy);
    public static readonly ErrorCode TicketExpired = new("AG1-AUT-002", ErrorClass.Policy);
    public static readonly ErrorCode TicketFenced = new("AG1-AUT-003", ErrorClass.Fenced);
    public static readonly ErrorCode TicketDigestMismatch = new("AG1-AUT-004", ErrorClass.Policy);
    public static readonly ErrorCode TicketVoided = new("AG1-AUT-005", ErrorClass.Policy);

    // Single-use authority: approvals and their grants.
    public static readonly ErrorCode ApprovalAlreadyConsumed = new("AG1-AUT-011", ErrorClass.Policy);
    public static readonly ErrorCode ApprovalExpired = new("AG1-AUT-012", ErrorClass.Policy);
    public static readonly ErrorCode ApprovalFenced = new("AG1-AUT-013", ErrorClass.Fenced);
    public static readonly ErrorCode ApprovalDigestMismatch = new("AG1-AUT-014", ErrorClass.Policy);
    public static readonly ErrorCode ApprovalStale = new("AG1-AUT-015", ErrorClass.Policy);

    /// <summary>An Approve that needs Windows Hello came without it (plan revision 92, C36); the question stays open.</summary>
    public static readonly ErrorCode HelloRequired = new("AG1-AUT-016", ErrorClass.Policy);

    // Journal.
    public static readonly ErrorCode JournalLocked = new("AG1-JRN-001", ErrorClass.Conflict);
    public static readonly ErrorCode JournalFenced = new("AG1-JRN-002", ErrorClass.Fenced);
    public static readonly ErrorCode JournalStorageFailure = new("AG1-JRN-003", ErrorClass.External);
    public static readonly ErrorCode ConcurrencyConflict = new("AG1-JRN-004", ErrorClass.Conflict);
    public static readonly ErrorCode IllegalTransition = new("AG1-JRN-005", ErrorClass.Bug);
    public static readonly ErrorCode UnknownEventType = new("AG1-JRN-006", ErrorClass.Validation);
    public static readonly ErrorCode JournalSchemaTooNew = new("AG1-JRN-007", ErrorClass.Integrity);
    public static readonly ErrorCode PayloadNotCanonical = new("AG1-JRN-008", ErrorClass.Validation);
    public static readonly ErrorCode PayloadInvalid = new("AG1-JRN-009", ErrorClass.Validation);
    public static readonly ErrorCode IdempotencyMismatch = new("AG1-JRN-010", ErrorClass.Integrity);
    public static readonly ErrorCode ResultMismatch = new("AG1-JRN-011", ErrorClass.Integrity);
    public static readonly ErrorCode HashChainBroken = new("AG1-JRN-012", ErrorClass.Integrity);
    public static readonly ErrorCode ProjectionMismatch = new("AG1-JRN-013", ErrorClass.Integrity);
    public static readonly ErrorCode NotAJournal = new("AG1-JRN-014", ErrorClass.Integrity);
    public static readonly ErrorCode QuickCheckFailed = new("AG1-JRN-015", ErrorClass.Integrity);
    public static readonly ErrorCode EntityNotFound = new("AG1-JRN-016", ErrorClass.Bug);
    public static readonly ErrorCode PreconditionViolated = new("AG1-JRN-017", ErrorClass.Bug);
    public static readonly ErrorCode BatchInvalid = new("AG1-JRN-018", ErrorClass.Validation);
    public static readonly ErrorCode EntityAlreadyExists = new("AG1-JRN-019", ErrorClass.Bug);
    public static readonly ErrorCode JournalUnreadable = new("AG1-JRN-020", ErrorClass.External);
    public static readonly ErrorCode JournalSchemaTooOld = new("AG1-JRN-021", ErrorClass.Validation);

    /// <summary>A projection's limit is reached, such as 50 active task-state entries (design spec P4.4 contract 2, plan revision 35); the message names it.</summary>
    public static readonly ErrorCode ProjectionCapacity = new("AG1-JRN-022", ErrorClass.Capacity);

    /// <summary>
    /// The journal is open read-only because it failed an integrity check when it was opened (audit J1, the read-only state
    /// of design spec §7.4 step 2): every write is refused with this code, and the message names the failure underneath
    /// (its code, the first bad sequence number when there is one) and how to repair it.
    /// </summary>
    public static readonly ErrorCode JournalReadOnly = new("AG1-JRN-023", ErrorClass.Integrity);

    // Blob store.
    public static readonly ErrorCode BlobTooLarge = new("AG1-BLB-001", ErrorClass.Capacity);
    public static readonly ErrorCode BlobDigestMismatch = new("AG1-BLB-002", ErrorClass.Integrity);
    public static readonly ErrorCode BlobNotFound = new("AG1-BLB-003", ErrorClass.Validation);

    // IPC framing and envelope.
    public static readonly ErrorCode FrameMalformed = new("AG1-IPC-001", ErrorClass.Validation);
    public static readonly ErrorCode UnknownKindOrMethod = new("AG1-IPC-002", ErrorClass.Validation);
    public static readonly ErrorCode EnvelopeInvalid = new("AG1-IPC-003", ErrorClass.Validation);
    public static readonly ErrorCode RoleNotPermitted = new("AG1-IPC-004", ErrorClass.Policy);
    public static readonly ErrorCode MethodUnavailable = new("AG1-IPC-005", ErrorClass.External);
    public static readonly ErrorCode HostUnreachable = new("AG1-IPC-006", ErrorClass.External);
    public static readonly ErrorCode HandshakeFailed = new("AG1-IPC-007", ErrorClass.Validation);
    public static readonly ErrorCode TooManyRequests = new("AG1-IPC-008", ErrorClass.Capacity);
    public static readonly ErrorCode HostAlreadyRunning = new("AG1-IPC-009", ErrorClass.Conflict);
    public static readonly ErrorCode HostDefect = new("AG1-IPC-010", ErrorClass.Bug);

    // Containment: profiles, launches and their readback (design spec §7.8).
    public static readonly ErrorCode LaunchRequestInvalid = new("AG1-CNT-001", ErrorClass.Validation);
    public static readonly ErrorCode ExecutableNotFound = new("AG1-CNT-002", ErrorClass.Validation);
    public static readonly ErrorCode ExecutableRefused = new("AG1-CNT-003", ErrorClass.Policy);
    public static readonly ErrorCode ContainmentProfileFailed = new("AG1-CNT-004", ErrorClass.Containment);
    public static readonly ErrorCode ContainmentSetupFailed = new("AG1-CNT-005", ErrorClass.Containment);
    public static readonly ErrorCode ContainmentReadbackMismatch = new("AG1-CNT-006", ErrorClass.Containment);
    public static readonly ErrorCode ContainmentVerificationFailed = new("AG1-CNT-007", ErrorClass.Containment);
    public static readonly ErrorCode WorkspaceNotGranted = new("AG1-CNT-008", ErrorClass.Policy);
    public static readonly ErrorCode ContainmentCleanupFailed = new("AG1-CNT-009", ErrorClass.Containment);

    // AG1-CNT-010 was the interim refusal of the network tier on a network Windows classes as public (plan
    // revisions 5 and 6, blocker B-P2-02). Plan revision 7 removed the refusal; the number is not used again.

    /// <summary>Windows refused a contained process for lack of system resources (error 1450); nothing ran.</summary>
    public static readonly ErrorCode ContainmentResourcesExhausted = new("AG1-CNT-011", ErrorClass.Capacity);

    /// <summary>
    /// Windows refused to start a sandbox that never ran before in this sign-in: its table of sandboxes is full until the user
    /// signs out of Windows or restarts it (measured 2026-12-03). Nothing ran, and trying again before that cannot help.
    /// </summary>
    public static readonly ErrorCode ContainmentNoRoomForNewSandbox = new("AG1-CNT-012", ErrorClass.Capacity);

    // Workspace and toolchain grants (design spec P2.4 contracts 3 and 5).
    public static readonly ErrorCode GrantRefused = new("AG1-GRT-001", ErrorClass.Policy);
    public static readonly ErrorCode GrantVerificationFailed = new("AG1-GRT-002", ErrorClass.Containment);
    public static readonly ErrorCode GrantNotFound = new("AG1-GRT-003", ErrorClass.Validation);
    public static readonly ErrorCode GrantAclFailed = new("AG1-GRT-004", ErrorClass.Containment);

    // Handle-relative workspace access (design spec §7.7).
    public static readonly ErrorCode PathRefused = new("AG1-PTH-001", ErrorClass.Validation);
    public static readonly ErrorCode PathRefusedReparsePoint = new("AG1-PTH-002", ErrorClass.Validation);
    public static readonly ErrorCode PathRefusedAlias = new("AG1-PTH-003", ErrorClass.Validation);
    public static readonly ErrorCode PathOutsideRoot = new("AG1-PTH-004", ErrorClass.Containment);
    public static readonly ErrorCode PathNotFound = new("AG1-PTH-005", ErrorClass.Validation);
    public static readonly ErrorCode PathAccessDenied = new("AG1-PTH-006", ErrorClass.Policy);
    public static readonly ErrorCode PathLimitExceeded = new("AG1-PTH-007", ErrorClass.Capacity);
    public static readonly ErrorCode PathCasMismatch = new("AG1-PTH-008", ErrorClass.Conflict);
    public static readonly ErrorCode DurabilityUnknown = new("AG1-PTH-009", ErrorClass.External);
    public static readonly ErrorCode WorkspaceIdentityMismatch = new("AG1-PTH-010", ErrorClass.Containment);
    public static readonly ErrorCode PathIoFailed = new("AG1-PTH-011", ErrorClass.External);
    public static readonly ErrorCode PathWrongKind = new("AG1-PTH-012", ErrorClass.Validation);

    // Tool execution (design spec §7.5, P3.4 contract 8).
    public static readonly ErrorCode ToolUnknown = new("AG1-TOL-001", ErrorClass.Validation);
    public static readonly ErrorCode ToolArgumentsInvalid = new("AG1-TOL-002", ErrorClass.Validation);
    public static readonly ErrorCode ToolHostFailed = new("AG1-TOL-003", ErrorClass.External);
    public static readonly ErrorCode ToolReceiptInvalid = new("AG1-TOL-004", ErrorClass.Integrity);
    public static readonly ErrorCode ToolTimedOut = new("AG1-TOL-005", ErrorClass.Capacity);
    public static readonly ErrorCode ToolOutputLimit = new("AG1-TOL-006", ErrorClass.Capacity);
    public static readonly ErrorCode ToolCancelled = new("AG1-TOL-007", ErrorClass.Cancelled);
    public static readonly ErrorCode EditNoMatch = new("AG1-TOL-008", ErrorClass.Validation);
    public static readonly ErrorCode EditAmbiguous = new("AG1-TOL-009", ErrorClass.Validation);
    public static readonly ErrorCode ToolCatalogInvalid = new("AG1-TOL-010", ErrorClass.Bug);
    public static readonly ErrorCode FileNotText = new("AG1-TOL-011", ErrorClass.Validation);
    public static readonly ErrorCode EditNoChange = new("AG1-TOL-012", ErrorClass.Validation);
    public static readonly ErrorCode RegexTimedOut = new("AG1-TOL-013", ErrorClass.Capacity);
    public static readonly ErrorCode ToolInterrupted = new("AG1-TOL-014", ErrorClass.External);
    public static readonly ErrorCode ToolNotRun = new("AG1-TOL-015", ErrorClass.Cancelled);

    /// <summary>
    /// A task state's reference does not resolve: no such file, another digest, or no such record (P4.4 contract 3;
    /// plan revision 37: <c>-013</c> was already <see cref="RegexTimedOut"/>'s).
    /// </summary>
    public static readonly ErrorCode ReferenceUnresolved = new("AG1-TOL-016", ErrorClass.Validation);

    /// <summary>The workspace is too large to certify, or a walk of it would leave something out (P4.4 contract 9; plan revision 39).</summary>
    public static readonly ErrorCode SourceTooLargeToCertify = new("AG1-TOL-017", ErrorClass.Capacity);

    /// <summary><c>.ag1s/ignore</c> is not UTF-8 text or breaks its limits (plan revision 39, V2).</summary>
    public static readonly ErrorCode IgnoreFileInvalid = new("AG1-TOL-018", ErrorClass.Validation);

    /// <summary>A verifier's program is in no toolchain granted to the workspace, or no such verifier is active (plan revision 40, C2).</summary>
    public static readonly ErrorCode VerifierUnavailable = new("AG1-TOL-019", ErrorClass.Validation);

    /// <summary><c>.ag1s/verify.json</c> cannot be read or breaks its shape or limits; no check runs until it is fixed (plan revision 42, R12).</summary>
    public static readonly ErrorCode VerifierFileInvalid = new("AG1-TOL-020", ErrorClass.Validation);

    /// <summary>The session runs 20 background jobs already, or has 200 job records; nothing was started (plan revision 51, J1).</summary>
    public static readonly ErrorCode JobLimitReached = new("AG1-TOL-021", ErrorClass.Capacity);

    /// <summary>A web page answered with a status other than success, or redirected too often (plan revision 76, C21).</summary>
    public static readonly ErrorCode WebPageRefused = new("AG1-TOL-022", ErrorClass.External);

    /// <summary>A web page is not text: an image, a PDF, audio, video or another binary type (plan revision 76, C21).</summary>
    public static readonly ErrorCode WebPageNotText = new("AG1-TOL-023", ErrorClass.Validation);

    /// <summary>No desktop app shows the preview of this session: it is closed, or the user closed the preview (plan P9.0, revision 167).</summary>
    public static readonly ErrorCode PreviewUnavailable = new("AG1-TOL-024", ErrorClass.Conflict);

    /// <summary>The preview cannot open what was asked: an address that is not this folder's or a job's, or a file it does not have (revision 167).</summary>
    public static readonly ErrorCode PreviewRefused = new("AG1-TOL-025", ErrorClass.Policy);

    /// <summary>The page did not load, or a read of it did not finish in its time (plan P9.0, revision 167).</summary>
    public static readonly ErrorCode PreviewFailed = new("AG1-TOL-026", ErrorClass.External);

    /// <summary>
    /// A generic model shell command tried to stop or kill an operating-system process. AG1 only
    /// permits lifecycle control through its own job record, so no shell process was started.
    /// </summary>
    public static readonly ErrorCode ProcessControlRefused = new("AG1-TOL-027", ErrorClass.Policy);

    /// <summary>
    /// A shell command in the user's normal-account tier requested UAC elevation, a credential store, or a clearly
    /// destructive machine-wide operation. AG1 refused it before starting a process.
    /// </summary>
    public static readonly ErrorCode HostControlSafetyRefused = new("AG1-TOL-028", ErrorClass.Policy);

    // Goals (design spec P4.4 contract 1; plan revision 43). AG1-GOL-002 is not used (R3).

    /// <summary>The session already has a goal that has not ended; a session pursues one goal at a time.</summary>
    public static readonly ErrorCode GoalInProgress = new("AG1-GOL-001", ErrorClass.Conflict);

    /// <summary>What was asked does not fit the goal's phase, or there is no goal.</summary>
    public static readonly ErrorCode GoalPhaseInvalid = new("AG1-GOL-003", ErrorClass.Policy);

    /// <summary>The completion transaction was rejected: an operation is pending, the evidence is missing, or a verifier is unmet (plan revision 46, R1).</summary>
    public static readonly ErrorCode GoalCommitRejected = new("AG1-GOL-004", ErrorClass.Validation);

    /// <summary>The goal stalled, or is stalled: nothing more runs for it until the user resumes it (plan revision 47, R1).</summary>
    public static readonly ErrorCode GoalStalled = new("AG1-GOL-005", ErrorClass.Policy);

    /// <summary>What remains of the goal's budget cannot pay for the next model request (plan revision 47, R5).</summary>
    public static readonly ErrorCode GoalBudgetExhausted = new("AG1-GOL-006", ErrorClass.Policy);

    /// <summary>A subagent ended without a result: it failed, ran out of its limits, or repeated itself (plan revision 52, T6 to T9).</summary>
    public static readonly ErrorCode SubagentFailed = new("AG1-SUB-001", ErrorClass.Conflict);

    /// <summary>A subagent reached one of its limits: its turns, its time or its tokens (plan revision 52, T6).</summary>
    public static readonly ErrorCode SubagentLimit = new("AG1-SUB-002", ErrorClass.Capacity);

    /// <summary>
    /// A subagent's write of a path outside its claims, a call its parallel step stopped before it ran, or a call the current step of
    /// an Ultra turn does not take (parallel subagents of 2026-12-03): nothing was written or run.
    /// </summary>
    public static readonly ErrorCode SubagentClaimRefused = new("AG1-SUB-003", ErrorClass.Policy);

    /// <summary>The repetition guard refused a call it had seen twice with the same result (plan revision 47, B14).</summary>
    public static readonly ErrorCode RepetitionBlocked = new("AG1-GRD-001", ErrorClass.Policy);

    /// <summary>The change cannot be undone, found before anybody was asked; no outcome is recorded (plan revision 50, U2).</summary>
    public static readonly ErrorCode UndoNotPossible = new("AG1-UND-001", ErrorClass.Conflict);

    // Policy outcomes as the model is told them: the reason code and nothing more (design spec §7.2).
    public static readonly ErrorCode ActionDenied = new("AG1-POL-001", ErrorClass.Policy);
    public static readonly ErrorCode SessionNotActive = new("AG1-POL-002", ErrorClass.Policy);
    public static readonly ErrorCode TurnInProgress = new("AG1-POL-003", ErrorClass.Conflict);

    // Model providers and transcripts (design spec P3.4 contracts 5 and 9).
    public static readonly ErrorCode ProviderStreamIncomplete = new("AG1-PRV-001", ErrorClass.External);
    public static readonly ErrorCode ProviderResponseMalformed = new("AG1-PRV-002", ErrorClass.External);
    public static readonly ErrorCode TranscriptMalformed = new("AG1-PRV-003", ErrorClass.Validation);
    public static readonly ErrorCode TranscriptExhausted = new("AG1-PRV-004", ErrorClass.External);
    public static readonly ErrorCode TranscriptMismatch = new("AG1-PRV-005", ErrorClass.Validation);
    public static readonly ErrorCode ProviderUnavailable = new("AG1-PRV-006", ErrorClass.External);
    public static readonly ErrorCode ProviderProfileInvalid = new("AG1-PRV-007", ErrorClass.Validation);
    public static readonly ErrorCode OfflineViolation = new("AG1-PRV-008", ErrorClass.Policy);
    public static readonly ErrorCode SseProtocol = new("AG1-PRV-009", ErrorClass.External);
    public static readonly ErrorCode ProviderStreamTruncated = new("AG1-PRV-010", ErrorClass.External);
    public static readonly ErrorCode ProviderOriginRefused = new("AG1-PRV-011", ErrorClass.Policy);
    public static readonly ErrorCode ProviderAddressRefused = new("AG1-PRV-012", ErrorClass.Containment);
    public static readonly ErrorCode SecretUnavailable = new("AG1-PRV-013", ErrorClass.Validation);
    public static readonly ErrorCode ProviderConnectFailed = new("AG1-PRV-014", ErrorClass.Transient);
    public static readonly ErrorCode ProviderTransferFailed = new("AG1-PRV-015", ErrorClass.Transient);

    // The vault (P6.4 contract 5; plan revision 90, design notes C35).

    /// <summary>A secret's kind, name or value breaks its limits; nothing was stored.</summary>
    public static readonly ErrorCode SecretInvalid = new("AG1-VLT-001", ErrorClass.Validation);

    /// <summary>The Windows Credential Manager or DPAPI refused a call; the vault is as it was, or the value could not be read.</summary>
    public static readonly ErrorCode VaultFailed = new("AG1-VLT-002", ErrorClass.External);

    // The adapters (P5.4 contracts 2, 5 and 8; plan revision 62, C2, C5, C6).
    public static readonly ErrorCode ProviderRequestInvalid = new("AG1-PRV-016", ErrorClass.Validation);
    public static readonly ErrorCode ProviderTransient = new("AG1-PRV-017", ErrorClass.Transient);
    public static readonly ErrorCode ProviderCapacity = new("AG1-PRV-018", ErrorClass.Capacity);
    public static readonly ErrorCode ProviderRejected = new("AG1-PRV-019", ErrorClass.External);
    public static readonly ErrorCode ProviderAuthentication = new("AG1-PRV-020", ErrorClass.External);
    public static readonly ErrorCode ProviderTimedOut = new("AG1-PRV-021", ErrorClass.Transient);

    /// <summary>A transcript the owner asked to be recorded cannot be written (P5.4 contract 11; plan revision 66, C3).</summary>
    public static readonly ErrorCode TranscriptRecordFailed = new("AG1-PRV-022", ErrorClass.External);

    /// <summary>The model's thinking fell into a loop and the answer was stopped, to be asked again (the live campaign of 2026-12-04, row D-P8-71).</summary>
    public static readonly ErrorCode ModelThinkingLooped = new("AG1-PRV-023", ErrorClass.Transient);

    /// <summary>
    /// The model server answered that it is still loading its model (llama.cpp's 503 <c>unavailable_error</c>), as after a restart (the second
    /// live campaign of 2026-12-04, row D-P8-74). Retried as any transient failure; a server on this PC is waited for instead.
    /// </summary>
    public static readonly ErrorCode ProviderLoading = new("AG1-PRV-024", ErrorClass.Transient);

    // Context compiler (design spec §7.12).
    public static readonly ErrorCode ContextTooLarge = new("AG1-CTX-001", ErrorClass.Capacity);
    public static readonly ErrorCode ContextBranchInvalid = new("AG1-CTX-002", ErrorClass.Bug);
    public static readonly ErrorCode ContextReplayMismatch = new("AG1-CTX-003", ErrorClass.Integrity);

    /// <summary><c>submit_summary</c> was called when the harness had not asked for a summary (plan revision 48, C7).</summary>
    public static readonly ErrorCode SummaryNotAsked = new("AG1-CTX-004", ErrorClass.Policy);

    // Host-mediated egress of tier T3 (design spec §7.6, "Host-mediated egress"). The first seven and the
    // twelfth are what the Host refuses; the eighth to the tenth are what the network did; the eleventh is a
    // request that is malformed.
    public static readonly ErrorCode EgressNotInOperation = new("AG1-EGR-001", ErrorClass.Policy);
    public static readonly ErrorCode EgressOutsideOperation = new("AG1-EGR-002", ErrorClass.Policy);
    public static readonly ErrorCode EgressSchemeDenied = new("AG1-EGR-003", ErrorClass.Policy);
    public static readonly ErrorCode EgressAddressLiteral = new("AG1-EGR-004", ErrorClass.Policy);
    public static readonly ErrorCode EgressPrivateAddress = new("AG1-EGR-005", ErrorClass.Policy);
    public static readonly ErrorCode EgressNotAllowed = new("AG1-EGR-006", ErrorClass.Policy);
    public static readonly ErrorCode EgressLimitExceeded = new("AG1-EGR-007", ErrorClass.Policy);
    public static readonly ErrorCode EgressNameNotResolved = new("AG1-EGR-008", ErrorClass.External);
    public static readonly ErrorCode EgressConnectFailed = new("AG1-EGR-009", ErrorClass.External);
    public static readonly ErrorCode EgressTransferFailed = new("AG1-EGR-010", ErrorClass.External);
    public static readonly ErrorCode EgressRequestInvalid = new("AG1-EGR-011", ErrorClass.Validation);
    public static readonly ErrorCode EgressNameNotPublic = new("AG1-EGR-012", ErrorClass.Policy);

    // The MCP wire (P7.4 contract 1; plan revision 104, design notes C3). What a server sends wrong is a dependency
    // failing; a bound hit is a capacity. None is retried, and no connection is reopened.
    public static readonly ErrorCode McpMessageTooLarge = new("AG1-MCP-001", ErrorClass.Capacity);
    public static readonly ErrorCode McpOperationTooLarge = new("AG1-MCP-002", ErrorClass.Capacity);
    public static readonly ErrorCode McpTooDeep = new("AG1-MCP-003", ErrorClass.External);
    public static readonly ErrorCode McpTooManyNodes = new("AG1-MCP-004", ErrorClass.External);
    public static readonly ErrorCode McpDuplicateKey = new("AG1-MCP-005", ErrorClass.External);
    public static readonly ErrorCode McpBatchRejected = new("AG1-MCP-006", ErrorClass.External);
    public static readonly ErrorCode McpMalformed = new("AG1-MCP-007", ErrorClass.External);
    public static readonly ErrorCode McpRevisionMismatch = new("AG1-MCP-008", ErrorClass.External);
    public static readonly ErrorCode McpCatalogTooLarge = new("AG1-MCP-009", ErrorClass.Capacity);

    // The MCP client (plan revision 106, design notes C5). Each leaves the connection broken; none is retried.
    public static readonly ErrorCode McpTimedOut = new("AG1-MCP-010", ErrorClass.External);
    public static readonly ErrorCode McpConnectionLost = new("AG1-MCP-011", ErrorClass.External);
    public static readonly ErrorCode McpServerError = new("AG1-MCP-012", ErrorClass.External);

    // The Streamable HTTP transport (plan revision 108, design notes C7).
    public static readonly ErrorCode McpEndpointRefused = new("AG1-MCP-013", ErrorClass.Validation);
    public static readonly ErrorCode McpHttpStatus = new("AG1-MCP-014", ErrorClass.External);

    // Registering a server (plan revision 110, design notes C9).
    public static readonly ErrorCode McpRegistrationInvalid = new("AG1-MCP-015", ErrorClass.Validation);

    // A server's catalog and its tools' trust (plan revision 111, design notes C10).
    public static readonly ErrorCode McpServerUnavailable = new("AG1-MCP-016", ErrorClass.Conflict);
    public static readonly ErrorCode McpServerDrifted = new("AG1-MCP-017", ErrorClass.Policy);
    public static readonly ErrorCode McpToolUnlisted = new("AG1-MCP-018", ErrorClass.Conflict);
    public static readonly ErrorCode McpTrustInvalid = new("AG1-MCP-019", ErrorClass.Validation);

    // The model's MCP tools (plan revision 112, design notes C11).
    public static readonly ErrorCode McpToolDrifted = new("AG1-MCP-020", ErrorClass.Policy);
    public static readonly ErrorCode McpCallRepeated = new("AG1-MCP-021", ErrorClass.Conflict);
    public static readonly ErrorCode McpToolNotGranted = new("AG1-MCP-022", ErrorClass.Policy);

    // A live server per session (audit 2026-12-02 T3): one that failed twice is not started again in the session.
    public static readonly ErrorCode McpServerDown = new("AG1-MCP-023", ErrorClass.Conflict);

    // The MCP catalog (2026-12-03): the registry could not be read; an entry or its package could not be added or installed.
    public static readonly ErrorCode McpCatalogUnavailable = new("AG1-MCP-024", ErrorClass.External);
    public static readonly ErrorCode McpCatalogEntryUnknown = new("AG1-MCP-025", ErrorClass.Validation);
    public static readonly ErrorCode McpPackageFailed = new("AG1-MCP-026", ErrorClass.External);
    public static readonly ErrorCode McpServerOff = new("AG1-MCP-027", ErrorClass.Conflict);

    // The github tool (plan revision 114, design notes C13).
    public static readonly ErrorCode GitHubUnavailable = new("AG1-GH-001", ErrorClass.Conflict);
    public static readonly ErrorCode GitHubStatus = new("AG1-GH-002", ErrorClass.External);
    public static readonly ErrorCode GitHubMalformed = new("AG1-GH-003", ErrorClass.External);
    public static readonly ErrorCode GitHubRepeated = new("AG1-GH-004", ErrorClass.Conflict);

    // The GitHub connection and the owner's access table (2026-12-03): a request the table does not allow, refused before it is sent;
    // a connection that could not be made; an access table that cannot be kept.
    public static readonly ErrorCode GitHubAccessDenied = new("AG1-GH-005", ErrorClass.Policy);
    public static readonly ErrorCode GitHubConnectFailed = new("AG1-GH-006", ErrorClass.External);
    public static readonly ErrorCode GitHubAccessInvalid = new("AG1-GH-007", ErrorClass.Validation);

    // The full GitHub connection (2026-12-03): a request to an endpoint the Host never calls, refused before anything is sent; a request
    // held back while GitHub's rate limit lasts; a sign-in GitHub no longer accepts and that could not be renewed.
    public static readonly ErrorCode GitHubEndpointRefused = new("AG1-GH-008", ErrorClass.Policy);
    public static readonly ErrorCode GitHubLimited = new("AG1-GH-009", ErrorClass.Capacity);
    public static readonly ErrorCode GitHubSignedOut = new("AG1-GH-010", ErrorClass.External);

    // GitHub stage 2 (2026-12-03): a push the Host refused before anything was sent (a deletion, a tag, a push not proven to only add
    // commits, commits whose bytes do not match their names); a push or fetch GitHub refused or answered with something that is not git's.
    public static readonly ErrorCode GitHubPushRefused = new("AG1-GH-011", ErrorClass.Policy);
    public static readonly ErrorCode GitHubGitFailed = new("AG1-GH-012", ErrorClass.External);

    // The turn loop (audit 2026-12-02 G5): a tool call the model's answer was cut off inside, at the output limit, and not run.
    public static readonly ErrorCode ToolCallCutOff = new("AG1-TRN-001", ErrorClass.Capacity);

    // Local models (owner's decisions of 2026-12-03): the library, the settings, the backends and the downloads. Each message says what
    // to do in plain words; the code is for the log.
    public static readonly ErrorCode LocalModelUnknown = new("AG1-LOC-001", ErrorClass.Validation);
    public static readonly ErrorCode LocalModelUnreadable = new("AG1-LOC-002", ErrorClass.Validation);
    public static readonly ErrorCode LocalSettingInvalid = new("AG1-LOC-003", ErrorClass.Validation);
    public static readonly ErrorCode LocalBackendRefused = new("AG1-LOC-004", ErrorClass.Conflict);
    public static readonly ErrorCode LocalDownloadRefused = new("AG1-LOC-005", ErrorClass.Conflict);
    public static readonly ErrorCode LocalDownloadFailed = new("AG1-LOC-006", ErrorClass.External);
    public static readonly ErrorCode LocalSaveFailed = new("AG1-LOC-007", ErrorClass.External);

    // The cost meter (2026-12-03): a request that would start beyond the owner's spend limit is not sent.
    public static readonly ErrorCode SpendLimitReached = new("AG1-USG-001", ErrorClass.Policy);
    public static readonly ErrorCode SpendLimitsUnsaved = new("AG1-USG-002", ErrorClass.External);

    // Skills (2026-12-10): a skill that is not installed, a folder AG1 cannot use as one, and an install or a change that could not be
    // made. Each message says what to do in plain words; the code is for the log.
    public static readonly ErrorCode SkillUnknown = new("AG1-SKL-001", ErrorClass.Validation);
    public static readonly ErrorCode SkillUnusable = new("AG1-SKL-002", ErrorClass.Validation);
    public static readonly ErrorCode SkillRefused = new("AG1-SKL-003", ErrorClass.Conflict);
}
