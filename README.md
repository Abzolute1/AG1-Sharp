# AG1 Sharp

AG1 Sharp is a Windows-native coding agent harness written in C#/.NET. It treats the model as untrusted: every action
the model asks for is journaled before it runs, authorised by a single-use ticket, and executed inside an
operating-system sandbox.

It works with a provider's API (Anthropic, OpenAI, Google, xAI, DeepSeek, Mistral, Moonshot, OpenRouter, or any
OpenAI-compatible server) or with a local model (llama.cpp, Ollama, LM Studio, vLLM, or a model file the app runs
itself). It has a WinUI 3 desktop app and a command-line client, `ag1s`; both talk to the same background Host and see
the same sessions. It also supports MCP servers and web search and fetch.

- User guide: `docs/user-guide.md`
- Website: https://znapfile.com

## Requirements

- Windows 11 version 23H2 (build 22631) or later, x64.
- No administrator rights are needed.

To build from source you also need:

- .NET SDK 10.0.402 or a later 10.0.4xx
- Visual Studio 2022 Build Tools with the C++ x64 tools (needed to link Native AOT executables)

## Install

From a release: download `AG1Sharp-Setup.exe` from the Releases page and run it, or download the release zip, extract
it and run `ag1s-setup.exe`.

From source: `build/Install-Local.ps1` builds a release and installs it, then checks the result: the files, the
Start-menu entry, the `PATH` and that `ag1s --version` names the commit just built.

The user guide, `docs/user-guide.md`, covers installing, removing, choosing a model and working with the app.

## Running a turn

In a project folder:

```powershell
ag1s                                         # a chat in this folder; an empty line ends it
ag1s provider add anthropic                  # add a key; a local model server is found without one
ag1s run --prompt "List the tests."          # a single turn
ag1s policy show                             # the mode, and the rules that allow without asking
ag1s host status                             # the background Host; `ag1s host logs` when it misbehaves
```

`ag1s run --prompt "..."` runs a single turn and exits with 0 (the model finished), 1 (the turn failed, was
cancelled or was cut short), 2 (the command line cannot be used), 3 (unsupported Windows) or 4 (an action
needed approval and nobody could be asked). `ag1s --help` lists every command by task. For tests, with
`AG1S_OFFLINE=1`, `--transcript fixtures/transcripts/p3-first-turn.jsonl` replays a recorded model, and
`--approve-script` answers its approvals from a file. `AG1S_DATA_DIR` puts the Host's data somewhere other than
`%LOCALAPPDATA%\AG1Sharp`, with a pipe of its own.

## Assemblies

| Assembly | What it is |
|---|---|
| `src/Ag1.Domain` | Pure domain: typed identifiers, SHA-256 digests, AG1-CJ1 canonical JSON, the error taxonomy, the operation/approval/session/epoch state machines, single-use `AuthorityTicket` and `ApprovalGrant`, the recovery planner, port interfaces. No package references, no I/O. |
| `src/Ag1.Contracts` | The journal event payloads and their registry, source-generated JSON, and the IPC frame and envelope codec with the hello messages. |
| `src/Ag1.Journal` | A SQLite journal: one writer, a hash chain over every event, projections enforced inside the append transaction, epoch fencing and recovery on open, a content-addressed blob store, full verification with projection rebuild. |
| `src/Ag1.Analyzers` | Roslyn analyzers: hygiene for single-use authority values and secrets. |
| `src/Ag1.JournalTool` | `ag1s-journal` (Native AOT): verify, dump, stats, selftest and salvage a journal. |
| `src/Ag1.Security.Windows` | Containment: AppContainer profiles and capability SIDs, workspace and toolchain grants that are revoked exactly, a launcher that proves a child's job limits and token by reading them back before the child runs, and handle-relative file access that never follows a link. |
| `src/Ag1.Probe` | `ag1s-probe` (Native AOT): run inside a containment tier, it attempts what the tier must forbid and reports each result; it also verifies a new grant and cleans up after a killed test run. |
| `src/Ag1.Tools` | The tool catalog as data, with JSON-schema validation of arguments and the text each result is shown as. |
| `src/Ag1.ToolHost` | `ag1s-toolhost` (Native AOT): runs inside a tier and executes the tools there, on handle-relative file access; commands are children in the same job. |
| `src/Ag1.Kernel` | The session actor, the turn loop, journal-first execution, the approval flow and the context assembler with the untrusted-content envelope. It sees the journal, the tool hosts, the model and the approver only as ports. |
| `src/Ag1.Providers` | The model providers. |
| `src/Ag1.Mcp` | The MCP client. |
| `src/Ag1.Host` | `ag1s-host` (Native AOT): the trusted process. It owns the journal's single writer, starts tool hosts inside containers and serves clients on a pipe only the current user can open. |
| `src/Ag1.Cli` | `ag1s` (Native AOT): the command-line client. It holds no authority; it shows what the Host tells it and asks the person at the console. |
| `src/Ag1.Desktop` | `ag1s-desktop`: the WinUI 3 desktop app. |
| `src/Ag1.Desktop.Presentation` | The desktop's pipe client, view models and design tokens. |
| `src/Ag1.Installer` | `ag1s-setup`: the installer. |
| `build/Ag1.Gate` | The gate runner that builds and verifies the repository. |

## What the journal guarantees

Each of these is proven by tests:

- An acknowledged event survives `Process.Kill()` (50 seeded kills of a real writer process).
- A writer from an earlier epoch cannot append; it fails on its next attempt and stays failed.
- On reopen, every unfinished operation, approval and ticket becomes terminal; nothing is replayed.
- A ticket or an approval is consumed at most once, ever; an approval is void once the workspace or the policy
  has changed since it was requested.
- Changing any byte of any stored payload or hash is detected, and the first bad event is named.

## What containment guarantees

Each of these is proven by tests. There are three tiers: T1 read-only, T2 write, T3 write and network. All three are
AppContainer processes in a Job Object, never elevated. Each tier of a workspace is its own AppContainer (and verifiers
a fourth), each with its own scratch folder, and contained processes run on a desktop of their own, so they cannot read
the screen.

- A contained process reads and writes only what its tier grants: it cannot write outside the workspace, read
  the user's profile, credential stores, a secret outside the grant or another workspace, or see the Host's
  environment.
- It cannot reach the Host's loopback listener, a listener on the machine's own LAN address, the Host's named
  pipe or the Host's datagram receiver, and nothing can connect to it.
- It cannot outgrow its job's memory or process limits, leave the job, open the Host process, read the
  clipboard, hear input through a hook, or write to the user's registry; and its whole tree is gone within two
  seconds of the job handle closing.
- Every launch fails closed: the job limits and the token are read back and compared before the child's first
  instruction, and the executable is pinned from hashing to process creation.
- A revoke puts back the security descriptor that was there before the grant, byte for byte.
- A path is resolved one component at a time from a handle; 50 hostile path strings are refused and 10,000 reads
  during a junction-swap race never return content from outside the workspace.

## What a turn guarantees

Each of these is proven by tests:

- A tool runs in exactly one way: proposed, decided by policy from structured facts (never from the text of a
  command), authorised by a ticket that is consumed once, and recorded as started before the request leaves the
  Host. An operation whose outcome never arrived is interrupted and is never run again; an interrupted file
  change is settled afterwards by reading the file.
- A change to a file is computed in the read-only tier first. That result is what the approver is shown, in
  full, and an approval is good for that action only, once, before it expires, and only while the workspace
  and the policy are what they were.
- In the command line the approval prompt has the alternate screen to itself, shows every field to its end
  with control characters made visible, and approves only for the typed word `approve` and the first six
  digits of the action's digest. Nothing the model prints can draw a look-alike: conversation text is stripped
  of every terminal control sequence.
- Whatever a tool returns reaches the model inside an envelope it cannot close, and only one piece of code can
  put a tool result into a request.
- A client is an owner only if it is the installed client in the user's own session; anything else can run
  turns and read events but can never approve, grant, change the policy or stop the Host, and an action that
  would ask is denied for it.
- Replaying a transcript twice writes the same journal, event for event.

## Build and test

Once per machine, online (downloads the pinned packages and the SBOM tool):

```
dotnet restore Ag1.slnx
dotnet tool restore
```

Then the whole repository is verified by one command, which runs offline:

```
dotnet run --project build/Ag1.Gate -c Release -- run P8
```

It restores in locked mode from an empty feed (`build/offline-feed`), builds with warnings as errors, checks
formatting and the source rules, proves the analyzers are loaded, runs every test suite including the process-kill
tests, publishes the Native AOT executables, runs the containment probes in all three tiers, checks the supply chain
(lock files, exact pins, SBOM, pinned CI actions, notices) and the coverage thresholds, and writes a report under
`artifacts/gates/`. Exit code 0 means every step passed.

The containment tests start real AppContainer processes. They are never elevated, they grant only directories
they create themselves, and they remove their profiles, grants and canaries again. They need an interactive
session and one network interface that is up; nothing leaves the machine, and nothing is bound to any address
but loopback, so the firewall is not involved. To prove that a hook inside a tier hears nothing, the probe
harness moves the mouse pointer one pixel and back a few times. If a run is killed half-way,
`ag1s-probe cleanup` removes what it left behind: what its manifest names, and the canaries. A profile no test
manifest names, such as one of a workspace you granted, is listed and kept.

## The journal tool

```
ag1s-journal verify <dir> [--json]     exit 0 valid, 2 integrity failure, 3 locked or unreadable
ag1s-journal dump <dir> [--from <seq>] [--to <seq>] [--stream <id>]
ag1s-journal stats <dir>
ag1s-journal selftest [--dir <d>]
ag1s-journal salvage <dir>             with the Host stopped: rebuild up to the first bad event, keep the old file in backups
ag1s-journal --version
```

## The probe

```
ag1s-probe run --tier <T1|T2|T3> --plan <file> --out <file>    attempt the 30 actions of the probe matrix
ag1s-probe check-grant --file <path>                           exit 11 read-only, 13 read-write
ag1s-probe cleanup [--check]                                   remove (or only report) what killed test runs' manifests name, and canaries
```

`run` is meant to be started by the harness inside a tier; it writes one JSON line per probe with the status the
system answered and `Allowed` or `Blocked`.

## Repository layout

| Path | Content |
|---|---|
| `src/` | One directory per assembly. |
| `tests/` | One xunit.v3 project per assembly, shared fakes in `Ag1.Testing`, the crash-writer process, the analyzer canary. |
| `fixtures/` | Text fixtures: canonical-JSON vectors, the IPC frame corpus, the hostile path strings, the sample workspace, the search queries and the model transcripts. |
| `build/` | The gate runner (`build/Ag1.Gate`), the empty restore source used during gates (`build/offline-feed`) and the local install script. |
| `docs/` | The user guide. |
| `artifacts/` | Build and gate output (not committed). |

## Engineering rules

Nullable reference types, warnings as errors, `AnalysisLevel=latest-all` plus Meziantou, Roslynator,
SecurityCodeScan and banned-API analyzers; exact package pins with committed lock files; no ambient clock,
randomness or identifiers in `src/` (they are injected); source-generated JSON only; tests are deterministic and
never sleep on the wall clock.

## Code signing policy

The programs of release 0.1.0 are not code-signed, so Windows may warn before running them. Signing is being arranged
through SignPath Foundation's programme for open-source projects. Once it is granted, this is the policy:

- Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
  [SignPath Foundation](https://signpath.org).
- Only files built from this repository's source by its `build` workflow, on GitHub's machines, are signed. Nothing built
  elsewhere is.
- Committers and reviewers: [Abzolute1](https://github.com/Abzolute1).
- Approvers, who approve each release for signing: [Abzolute1](https://github.com/Abzolute1).

### Privacy

This program will not transfer any information to other networked systems unless specifically requested by the user or
the person installing or operating it. AG1 Sharp contacts only the services you set up: the model provider you choose
(your prompts, and what the model reads, go there), web search if you turn it on, GitHub if you connect it, and any MCP
server you add. With a local model, the conversation stays on your PC.

To remove AG1 Sharp, run `ag1s setup uninstall`; the user guide says what it removes and what it keeps.

## Licence

MIT - see [`LICENSE`](LICENSE). Third-party components are listed in
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
