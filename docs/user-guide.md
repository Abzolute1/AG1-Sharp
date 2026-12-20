# AG1 Sharp user guide

AG1 Sharp is a coding agent for Windows 11. The desktop app and the `ag1s` command share sessions
through a background service called the Host. The Host checks tool requests against your settings, asks
for approval when required and records actions in the journal. Start with Standard access.
[Review what each level allows](#how-much-it-may-do-without-asking) before using Full access.

## What you need

- Windows 11 version 23H2 (build 22631) or later, x64. No administrator rights are needed.
- A model: an API key from a provider (Anthropic, OpenAI, Google, xAI, DeepSeek, Mistral, Moonshot, OpenRouter), a model
  server already running on your PC or network (llama.cpp, Ollama, LM Studio, vLLM), or a model file the app runs for you.

## Install

Get the installer from the [download page](https://znapfile.com/) or a
[GitHub release](https://github.com/Abzolute1/AG1-Sharp/releases). The installer is unsigned.
Check its SHA-256 against the matching release before you open it. The download page can compare the file
locally in your browser. If the checksum differs, discard that download.

If you chose the ZIP, check its SHA-256 and extract it. Open `ag1s-setup.exe` or run this command
from the extracted folder.

```
ag1s setup install
```

It checks every file against the release's `manifest.json` and installs nothing if one differs. It copies the program to your
programs folder, adds it to your `PATH`, adds "AG1 Sharp" to the Start menu, and registers it in Windows' list of apps. Open a
new terminal afterwards so the `PATH` change applies.

From the source code, `build/Install-Local.ps1` builds a release and installs it the same way, then checks the result: the
files, the Start-menu entry, the `PATH` and that `ag1s --version` names the commit just built. Its logs are in
`%USERPROFILE%\AG1 Sharp\install-logs`.

To remove it:

```
ag1s setup uninstall
```

The Host first shows you what it will undo and asks you: every workspace grant (each folder's permissions are put back) and the
containers it made. Your data, sessions and journal are kept and named. `ag1s setup uninstall --purge` also deletes the data and
every key the Host keeps.

## Choose your model

Nothing needs to be set up before a first chat if a model server already runs on this PC: the Host looks for llama.cpp,
Ollama, LM Studio and vLLM on their usual ports and offers what they serve.

To use a provider, open **Settings → Models → Add provider**. Choose the provider and select **Add key**.
For a compatible server, use **Custom server**. Check the address before saving. If two servers offer the same model,
AG1 keeps their connections separate. To change which models appear under the message box, use the switches in **Models**.
The model for new sessions is on the same page. Choosing a different default leaves existing conversations on their current model.

To add an Anthropic key from a terminal, run the following command.

```
ag1s provider add anthropic
```

The prompt hides your key while you type. After the provider accepts the key, AG1 stores it in Windows
Credential Manager. Values longer than 2,048 bytes are encrypted by Windows and kept in the local journal.
AG1 uses the key to contact the provider and keeps it out of the model’s messages.

If AG1 closes during a change, it checks the journal before using saved keys again. An unfinished change
leaves the previous key in place. Once the journal records a replacement or deletion, AG1 finishes that
change on the next use. If the journal opens read-only, pending changes wait until it is writable again.

Use `ag1s provider list --models` to see the available models and `ag1s provider remove anthropic` to forget a key.
A server on your network that speaks OpenAI's API is added with `ag1s provider add openai-compatible --url http://192.168.1.20:8000/v1`.

```
ag1s model list                         the models you can use; * marks the one in use
ag1s model use claude-sonnet-5-5        the model of new sessions
```

When you have not chosen, a new session takes a sensible default: with an Anthropic key that is Sonnet 5.5, never the most
expensive model. In the desktop, the model menu under the message box chooses the model and how hard it thinks (its effort).

OpenAI's models are reached on OpenAI's Responses API and Google's Gemini models on Gemini's own API. Both connections were built
from the providers' documentation and have not yet been tried against the live services. Anthropic's connection has been tried
on Sonnet 5.5.

## Local models

Open **Settings → Local models** to add a file, manage downloads or change the backend that runs the model.
You can also manage local models from a terminal.

```
ag1s local spec                         this PC's graphics card, its memory, the system memory and the processor
ag1s local models                       your model files, and whether each fits this PC
ag1s local models add D:\models\qwen.gguf
ag1s local download models              recommended models, and whether each fits
ag1s local download llamacpp            the tested llama.cpp build for this PC, into a backend of its own
```

Adding a model uses the file in its current location. By default new model downloads go to
`%USERPROFILE%\models`. AG1 checks published checksums when available and keeps each llama.cpp build
separate so you can go back to an earlier one. Each model keeps its own settings.

Use `ag1s local download` to list downloads and `ag1s local download watch <id>` to follow one.
You can stop and resume a download, including after a restart. If the source changed or AG1 cannot verify
that the server is offering the same file, it may download the file again from the beginning. If a file
at the destination belongs to another download, move it somewhere safe or finish that download first.

A Strata server you run yourself on one of llama.cpp's ports (8080 or 9931) is found like llama.cpp and offered as "Strata on this PC", with the
reasoning levels its model's chat template takes. For a model of the Qwen 4 family, as the server names it, Off uses the
publisher's settings for answers without reasoning, and an answer may run to 65,536 tokens.

## What it costs

The usage view counts tokens reported by your provider, including cache reads, cache writes and reasoning.
It also counts reported usage from summaries, suggested replies and interrupted attempts, even if they
never appear as answers in the chat. When a price is available, AG1 uses the rates in its catalog at the
time of the request. Your provider’s bill can differ, especially if a request ends without a usage report.
Models without a known price show **No price**. AG1 assigns no provider charge to local models.

```
ag1s usage                    one row per session, its subagents beneath it
ag1s usage --by day           or per day, or --by model
ag1s usage --since 2026-12-01
```

Under **Settings → Models → Usage and cost**, set a session limit, a daily limit or both. Both start empty.
A session includes its subagents. When a limit is close, a new request can wait for other calls to finish.
AG1 stops new paid requests once recorded costs reach a limit. A request already running can take you over
the limit. Calls with no known price add nothing to the total. See [Create and edit images](#create-and-edit-images)
for separate image charges and restrictions.

The same limits are available from the command line.

```
ag1s usage limit --session 5 --day 20
ag1s usage limit --no-day-limit
```

DeepSeek charges half price outside its peak hours, except that it also counts Chinese public holidays as off-peak, which this
build cannot tell; a request in a peak hour is shown as costing "at most" the peak price.

## Your first session

In the desktop, choose New session and type. With no folder chosen, the session works in a folder of its own,
`%USERPROFILE%\AG1 Sharp`, which it makes and grants by itself. The chat joins the list with your first message, titled by it;
New session again, before you have written anything, opens the same empty chat instead of making another.

In a terminal, grant the folder the agent may work in. The Host shows you what the grant allows and asks you first:

```
ag1s workspace grant C:\code\my-app
```

Then, in that folder, just type `ag1s`: it starts a chat there with your default model, and an empty line ends it. One turn at a
time works too:

```
ag1s run --prompt "List the projects and their tests."
```

`--workspace C:\code\my-app` names another folder than the one you are in. `ag1s --help` lists everything by task. What is asked
first depends on the access level, below.

### While the model is working

Press **Enter** to send a short text update during a run. For example, ask for a progress report or correct a file
name. The current model response and its tool calls finish first. You’ll see **After this step** above the message
box while the update waits. The chat shows it where it entered the conversation, even when you reopen the chat.

Choose **Queue** or press **Ctrl+Enter** to send a separate message when the turn ends. Attachments, slash commands,
plans, goals and messages longer than 8,192 characters also wait for a separate turn. If a turn ends before it can
take your update, AG1 returns the text to your draft. Press **Esc** or choose **Stop** to stop the running turn.

### Drafts and folders

Switching sessions keeps the unsent text and attachments with their original chat while the window stays open.
Closing the app clears these drafts. If a send fails while you are typing, AG1 puts your earlier message ahead
of your new text.

Before you send the first message you can select the folder above the text box. Your words and long pastes move
with you. AG1 checks attached files by their original paths. Files the new folder cannot use and references to a
mockup board stay with the original chat. If the destination already has a draft, AG1 leaves both drafts in place.

### Appearance and navigation

Choose **Settings → Appearance** for Graphite, Tokyo, Light or Follow Windows. At narrow widths the settings list
shows icons. Hover over an icon to see its name. Widen the window to see the labels and search field again.

To hide reasoning, open the chat title menu and turn off **Show model thinking**. The same switch is under
**Settings → Appearance**. It applies to all chats. While the model reasons, you’ll see a single activity line.
Turn the switch back on to read any reasoning saved with earlier answers. This preference changes only the display.
It doesn’t change what the model generates or how many tokens it uses.

## Create and edit images

Use the message box in your chat. You can ask a supported chat model to make a picture, or choose an
image model directly. With an image model selected, every message is a picture request. You can start
with **Local image** on the welcome screen without adding a chat model.

### Choose where images are made

- **On this PC.** Open **Settings → Local models → Local images**. For a WebUI-compatible server
  running on this PC, set **Server port** to its API port and choose **Local image size**. AG1 uses
  `127.0.0.1` and defaults to port 7860. Use a server you trust. If you already have a configured
  **Qwen Image 2.1 Turbo** installation, choose **Start** in the same section. AG1 verifies its files
  before launch and manages the port. Choose **Stop** to release memory. The installer does not include
  model weights.
- **OpenAI.** Add your OpenAI API key in **Settings → Models**. Under **OpenAI Images**, enable
  **Use OpenAI Images** and choose the model and default size. This enables the **OpenAI Image** entry
  in the model menu and image generation in supported OpenAI chats. API charges are separate from a
  ChatGPT subscription. AG1 blocks paid image requests while a spending limit is active. Stopping a
  request in AG1 cannot guarantee that the provider stops processing or billing it.

To send your description straight to the image provider, select **Local image** or **OpenAI Image**
in the model menu below the message. To stay with a compatible chat model and let it use your local
server, turn on **Let chat models make images** in **Local images**. Ask directly, for example,
“Create an image of a cow with wings made of clouds.” The picture appears in the conversation.

### Change a picture

Paste a picture, drop it into the message box or attach it with **+**. Send a description of the change.
For example, “Give me a red flannel shirt. Keep my face, pose and background the same.” A new attachment
takes precedence over the previous picture. A supported provider can edit a still PNG, JPEG, WebP or
BMP. The import limit is 20 MB. AG1 may resize large images on this PC before sending them.

For a follow-up, type the next change in the same chat, such as “Make the shirt blue instead.”
To work from an earlier result, select **Edit** on that picture. You can paint a selection to limit the
change or leave it clear to edit the whole picture. A text instruction alone cannot guarantee that every
other detail stays identical. **Save as…** exports a copy. Your original file stays untouched.

**Where your photo goes.** An edit can send the entire working image, your prompt and the selection
to the image provider, even when you select a small area. A hosted chat model can also receive attached
photos when it uses a local image tool. For a fully local edit, select **Local image** directly and
use a local server that processes images on this PC.

## Project instructions

Rules you would otherwise repeat in every prompt, such as "use pnpm" or how to build and test, can be written once in an
`AGENTS.md` in the root of the folder; when there is none, a `CLAUDE.md` there is used instead. Before each turn the Host reads
the file as it is then and sends it with the prompt, so a change you make during a session counts from the next turn, never in
the middle of one. The model is told that the file is the project owner's rules for how to work: it is not a task, and it cannot
widen what the access level allows. A folder or a link with that name is passed over.

The model is given at most the first 12 KiB (12,288 bytes) of the file, cut at the end of a line, and is told how large the file
is and from which line it can read the rest itself. A file that is empty or is not UTF-8 text is not given at all. When a chat
starts in a terminal, one line says which file is given and how large it is, how much of it when it is larger, or why it is not
given. In the desktop, the session panel's Context lists it as "Project instructions" with the file's name.

It is on until you turn it off, for every session from its next turn: in the desktop, Settings, then Working memory; in a terminal:

```
ag1s context instructions             whether it is on
ag1s context instructions off
ag1s context instructions on
```

`ag1s context explain --session <session>` says which file each request was sent with: its name, its size, whether it was cut,
and the start of the digest of the text that was sent, with a new line each time that changed.

## How much it may do without asking

The access level decides what is asked. There are three, and Standard is where you start:

```
ag1s policy mode standard
```

- **Standard** (`standard`) lets the agent read and edit files in the workspace and run ordinary commands
  in a sandbox without network access. Protected writes can require approval. If the sandbox blocks a command,
  you can approve a retry with your Windows account permissions once or for the session. Review the exact
  command first. Web search and fetch use separate permissions. After the session reads outside content,
  the Host can ask before sending data out, including for long searches or URL queries.
- **Full access** (`full-access`) can start shell commands and background jobs directly with your normal
  Windows account permissions. They can reach files outside the project and use the network without first
  trying a sandbox. This does not request administrator rights. Some actions still need approval, including
  changes to user memory and actions marked to ask in GitHub or MCP settings.
- **Locked down** (`locked-down`) keeps shell commands in the sandbox and asks before changes and commands
  under the default rules. GitHub requests, including reads, need approval.

On GitHub, `standard` and `full-access` follow your GitHub settings (below): what is allowed runs and shows in the chat, what is
set to ask asks, what is off is refused with a sentence saying where to change it. One question stays at every level: after a
session has read content from outside, a write to a GitHub repository that is not the folder's own, or to a public repository
while the folder's own is private, asks first.

`ag1s policy show` shows the level and the rules. A run can be stricter than the default, or looser after you approve it:
`ag1s run --workspace C:\code\my-app --access full-access`. A session's level can be changed while it runs, from its next
action: `ag1s session access <session> locked-down`; `default` follows the default again.

### Reviewing a request

Under **Settings → Access → Approval cards**, choose **Full** to open each request with its details visible.
Read through the entire request to enable approval. The **Small** setting lets you approve from the summary.
Expand it with **Alt+D** to inspect the exact command or change. Check the folder, the scope of the approval
and whether the command will run with your Windows account permissions before deciding.

## Goals

A goal runs until its checks pass, the budget runs out, or it stalls:

```
ag1s run --workspace C:\code\my-app --goal "Make the failing parser tests pass" --criterion "dotnet test passes"
```

A goal's time budget counts only the time the Host runs and the goal is at work: not the hours the PC is off, not the time
between turns, and not the time a question waits for your answer. It is at most 40 hours, and its last 15 % is kept for
checking the work. Add `--plan-first` to have it plan first: nothing can change the workspace until you accept the plan. A large goal started
without it (400 lines of specification files given with `--spec`, or 8 criteria and requirements together) is first offered plan
first, as a card that says it comes from AG1, not the model: press "Plan first" or "Start now", or answer from a terminal with
`ag1s session send <session> --prompt "Plan first"`. The answer works after a restart of AG1 too. `ag1s plan offer off` (or the
switch in Settings → Models) turns the offer off for every goal; a script passes `--no-plan-offer` to `ag1s run` instead,
and its goal starts as given with nothing recorded as declined. The dev runner `build\Invoke-DevSupervisedRun.ps1` passes it unless
you give `-PlanOffer`.

AG1 checks the latest result for each build or test attached to the goal. A passing result from an earlier
attempt cannot replace a later failure. After changing the source, the agent must run the checks again.
AG1 can account for a known failure that was present before the work began. A check you mark as mandatory
must pass. For example, add `--requirement "parser=dotnet.test:Parser tests pass"` to a .NET goal.
A drop in the test count can send the work to review. If the check configuration changed after an
update, review the new configuration before resuming.

AG1 supports .NET (`dotnet test`) and Node (`node --test`) projects. When a goal ends in review,
answer it with `ag1s goal review <session> accept` or `return`. Use `ag1s goal cancel <session>`
to abandon it.

`ag1s session list` shows each goal's state in words: planning, its plan waits for your approval, working, checking its work,
waits for your review, stalled (and why, such as no progress in three turns in a row), paused by you, paused at a limit of its
budget, completed or abandoned. Where something is for you to do, the line names the command: `ag1s goal review`,
`ag1s goal resume` for a stalled or paused goal (one paused at a limit of its budget needs new limits), or `ag1s goal continue`
when the goal is at work but no turn runs.

A goal keeps going by itself. When a turn ends and the goal is not complete, the harness starts the next turn with a short
note of its own, marked "From the harness, not the owner", that names what is still open and the budget left. It stops when
the goal is done or waits for your review, when it stalls (three turns in a row change nothing, or the model repeats itself),
when a budget runs out, when you cancel it, when a turn fails, or when the model answers three times in a row without doing
anything. A question that waits for your answer stays waiting. After the Host restarts, a goal that was at work waits for you:
send a message, or choose Keep going in the app, and it goes on.

Open the access menu under the message box and choose **Goal**. Your next message becomes the goal.
In **Goal options**, enter one success criterion per line and choose a budget. AG1 keeps these choices
for the folder. During a run, select the goal above the message box to see its progress and controls.

| Budget | Model requests | Tool calls | Tokens | Hours of work |
| --- | --- | --- | --- | --- |
| Standard | 300 | 500 | 2 million | 4 |
| Long | 900 | 1,500 | 6 million | 10 |
| Overnight | 3,000 | 5,000 | 20 million | 16 |

Custom sets each number yourself, up to the Overnight numbers and 40 hours. The goal appears above the message box.
Select it to see the current turn, budget use, completion criteria and latest check results. Choose **Keep going** to send
the model back to work, **Resume** after a stall or **Cancel goal** to end the goal. When the model requests a review,
open the same goal to read its account and accept the work or return it for changes. The session's row in the sidebar says Goal while it works, Done when it is complete
and Stalled when it waits for you, and Windows tells you when a goal ends or stalls.

## Several agents at once, and Ultra

The agent can hand parts of its work to helper agents. When it starts several in one step, they work at the same time, up
to the session's agents limit: 4 unless you set another, from 1 to 16. A helper that changes files names the files it will
change first; two helpers never change the same file at the same time, and one that tries to change a file it did not name
is stopped before it writes. At a limit of 1 the helpers work one after another. A model on your own computer or network
always works with one at a time.

```
ag1s run --workspace C:\code\my-app --agents 2
```

With a cloud model that uses tools and has the extra high reasoning level, a session can run as Ultra:

```
ag1s run --workspace C:\code\my-app --ultra --prompt "Add an export to CSV with tests."
```

Each turn then goes in steps the harness enforces: scouts read the code to map the task; the agent splits the work into parts,
each with the files it will change; builders do the parts at the same time; a fresh agent that has not seen how a part was
built checks it with the project's tests, and a part that fails goes back to a builder with what was found, at most three
builds in all; finally the agent puts the work together and tells you which parts were verified and which were not. Before
it starts, it says roughly how many agents it will use. Ultra uses more of your model's tokens than a single agent, and every
helper's model use counts against a goal's budget as the agent's own does. It is never offered for a model that runs on your
own computer.

## Files and changes

Open the details panel at the top right of a chat. Under **Outputs**, select a filename to preview it or a drawing
to enlarge it. Use the menu beside a file to copy its path or select it in File Explorer. Choose **Review change in
chat** when available to go straight to the edit. Under **Changes**, choose **Review** to browse the changed files
together. The folder near the top of the panel has its own menu to open it in Explorer or copy the folder path.

A wide window can show the chat and preview side by side. In a narrow window, the preview covers the
chat. Close the preview to get back to the chat and its details. To inspect what happened during a run, expand
the command, search or edit in the conversation.

If you save a change while AG1 is working on the same file, its built-in edit tool can refuse an old
request. AG1 asks the model to read your version and check the intended location before trying again.
The edit also stops if the bytes change between the preview and the save. Review the result in **Changes**.
Shell commands and external tools can still change files independently.

## The preview

When the agent builds a web page or a small game, it can look at it. While the desktop app is open, it opens a file of the
chat's folder, such as `index.html`, in a pane on the right of the chat, reads the page's text and console, and runs short
scripts in it to check what it drew or how it behaves. You see the same page and can click and type in it at any time; the
agent's next look sees what you did. Reload and Close are at the top of the pane. Without the desktop app (`ag1s` alone) the
agent is told there is no preview.

The pane shows only the chat's own folder, read-only, from this computer: hidden folders such as `.git` are not shown, and
nothing in it can change your files. A page that tries to go to another site stays where it is and says so in one line. What
the page loads from websites over https (a script library or a font) follows how much the chat may do: Locked down refuses it,
Standard asks you once per site and remembers it for the folder, and Full access loads it. Once the chat has read something it
cannot trust, and a page in the preview counts, Standard and Full access both ask you once per site in that chat. Addresses of
this computer and its network are always refused, and so is plain http. The pane keeps nothing after the app closes: no cookies, no storage, no downloads.

## Mockups

Ask the agent for a mockup ("sketch the settings page", "show me three logos") and it draws it beside the chat, on the chat's
board of mockups in the same pane, without writing anything into your folder. Each mockup has a name: mockups with different names
stand side by side on the board, and when the agent changes one it draws a new version under the same name. A frame shows its
mockup's latest version; the arrows on its label step back and forth between the versions, and every version stays there. A
mockup drawn without its own styling takes the app's look, light or dark.

What you can do with a mockup, from its label on the board:

- Approve sends "Approved: mockup home, version 2.", for example: the mockup's name and the version you are looking at, never its
  title, which the agent wrote. It is sent at once when the chat can take a message and neither Plan nor Goal is turned on under
  the message box; while a turn runs, or with Plan or Goal on, it waits in the message box for you to send it.
- Ask for changes names that mockup and version above the message box and puts you in the box. What you write is sent beginning
  with "About mockup home (version 2):", for example. Choosing a mockup on the board names it there too; the × takes it off.
- Try lets you click and type in it where it is; Esc stops. Open shows it alone at full size, and the pane's header leads back
  to the board.
- Save asks where to keep the version shown: as a web page, whole in itself, or as a picture of it at its own size.

A mockup's own button may put text in your message box (at most 500 characters) when you click it, or press a key in it, while you
try the mockup: one click puts in at most one text, after anything you have typed, and another takes a click once about five
seconds have passed since your last; nothing is ever sent. A click in a mockup within six seconds of your last click or key press
on the board itself puts nothing in the box. A mockup cannot do it by itself,
on loading or on a timer, and neither can the agent's own script in it. Each mockup the agent shows
is also a card in the conversation, with its title, name, version and size; its Show brings the board forward at that version.

A mockup is kept with the chat in your data folder, never in the project, and drawing one asks nothing at any access level. It
reaches nothing outside itself: no network, no site, no file of your folder. A version is at most 1 MiB, a mockup keeps at most
30 versions, and a chat at most 100 mockups; the agent is told when it reaches a limit. Mockups are shown in the desktop app: when
it is not open, the mockup is kept all the same and the agent is told to say so. It works the same with a model on your own
computer as with any other.

## Sessions, undo and the Host

- `ag1s session list` lists your sessions and what each is doing; `ag1s session resume <session>` continues one that was paused
  because the Host stopped while it was in the middle of work. A session that was idle is not paused by a restart. In the desktop,
  opening a paused session or sending it a message continues it.
- A turn belongs to its session, not to the window or terminal that started it: close the desktop and the turn goes on; open it
  again and you see where it is. A question it asks meanwhile waits 30 seconds for you to come back, and is then answered no.
  `ag1s run --prompt "..." --detach` starts a turn and returns at once; `ag1s session stop <session>` stops a turn. In a terminal,
  Ctrl+C stops the turn you are watching. `ag1s session send <session> --prompt "..."` (or `--prompt-file`) sends a message into a
  session as the desktop's message box does and prints its turn, with the decision card's replies under it when it ends with one;
  `--detach` returns once the turn has started. A session with a turn running or an active goal takes no message.
- `ag1s session rename <session> "Title"`, `pin`, `unpin`, `archive` (`ag1s session list --all` still shows it), `restore` and
  `delete`. A deleted session leaves every list for good; the journal keeps its record.
- `ag1s undo <operation>` puts back a file one write or edit changed, if it is still as that change left it.
- `ag1s host status` says whether the Host is running; `ag1s host stop` stops it. It also warns when you have opened many folders
  since you last signed in to Windows: Windows keeps room for only so many sandboxes until you sign out, every program's together.
  Each folder takes up to four, the first time its commands run; opening it again, even after removing it, takes none. If the room
  runs out, a folder you have not worked in since you signed in cannot run commands until you sign out of Windows and back in, or
  restart.
- `ag1s context explain --session <session>` shows how each request's context was put together.

### Looking at what a session did

These commands read a session and change nothing:

```
ag1s session read <session>                         its last turns: each prompt, the model's reasoning and answers, its tool calls
ag1s session read <session> --results               each call's result after it
ag1s session read <session> --result <call> --turn <turn>    one call's whole result
ag1s session timeline <session>                     the run in time order, then the totals
```

`session read` starts with the session's line from `ag1s session list` and shows at most the last 20 turns (`--turns` takes
fewer); when there are earlier ones, a line gives the `--before` that reads them. Each answer says its tokens and how long its request took, each call how long it ran, and a call the
sandbox blocked that then ran with your full rights says that what is shown is that second run. With `--results`, a long result is
shown as its first and last 1,500 characters, with a line saying how many were cut and the command that prints all of it.
`--result` takes the call id the result lines show; `--turn` is needed only when the same call id was used in several turns. A
result is printed up to 1,048,576 characters.

`session timeline` lists each turn and model request with its time, tokens (cached and written to the cache) and duration, each
retry with its error code, rebases, compactions, calls the repetition guard blocked, and each change of the goal's state; then the
totals of each.

### Output for scripts

`ag1s session list`, `ag1s session read`, `ag1s session timeline`, `ag1s usage` and `ag1s context explain` take `--json`. The
command then prints one JSON document on one line and nothing else; errors go to the error stream, and the exit code is the text
output's. Every document begins with `version`, which is 1: members are only ever added, and a renamed or removed one comes with
a new version. Names are camel case; a member with no value is left out rather than written as null; text that is not ASCII is
written as `\u` escapes. Times are UTC and durations milliseconds (`...Ms`).

- `session list`: `sessions`, each with `sessionId`, `workspaceId`, `state` (`active`, `suspended`, `closed`), `title`, `mode`
  (its access level, when it has its own), `run` (`idle`, `running`, `needsApproval`, `stalled`, `paused`, `pausedAtLimit`,
  `reviewRequired`), `busy`, `asking`, `pinned`, `archived`, `tainted` (it has read content from outside), `lastActivityUtc`,
  `line` (the text output's line) and, for a goal, `goal`: `phase`, `state` (`planning`, `planWaitsForApproval`, `working`,
  `workingNoTurn`, `checking`, `completing`, `waitingForReview`, `stalled`, `paused`, `pausedAtLimit`, `completed`,
  `abandoned`), `words`, and `stallReason` (`noProgress`, `repetition`, `budgetExhausted`, `usageUnresolved`, `paused`).
- `session read`: `session` (as in the list), `turns`, and `earlierBefore` when earlier turns exist. A turn has `turnId`, `seq`,
  `startedUtc`, `outcome`, `durationMs`, `goalTurn`, `prompt`, `promptCut`, `answers` and, when the turn ended with a decision card,`n  `offer`: `question`, `explanation`, `replies`, `state` (`open`, `chosen`, `replied`) and `chosenReply` (from 1); an answer has `request`, `text`,
  `textCut`, `reasoning`, `reasoningCut`, `stop`, `inputTokens`, `outputTokens`, `durationMs` and `calls`. An optional `steering` field holds the owner’s update after those calls. A call has `callId`,
  `tool`, `summary`, `arguments` (JSON text), `outcome`, `detail`, `level`, `errorCode`, `fullRights`, `durationMs` and, with
  `--results`, `result`: `length`, then either `text` (all of it) or `head`, `tail` and `cutCharacters`.
- `session read --result`: `sessionId`, `turnId`, `request`, `callId`, `tool`, `outcome`, `detail`, `length`, `text`, and
  `whole` (false when `text` is only the first 1,048,576 characters).
- `session timeline`: `sessionId`, `firstUtc`, `lastUtc`, `entries` and `totals`. Each entry has `seq`, `atUtc`, `offsetMs`
  (since the first entry), `kind` and `text`, and the members of its kind: `turnId`, `turn`, `request`, `number`, `durationMs`,
  `goalTurn`, `outcome`, `requests`, `inputTokens`, `cachedTokens`, `cacheWriteTokens`, `freshInputTokens`, `outputTokens`,
  `reasoningTokens`, `stop`, `attempt`, `delayMs`, `errorClass`, `code`, `reason`, `tokensBefore`, `tokensAfter`,
  `cacheLostTokens`, `tool`, `compactionId`. The kinds are `session.created`, `session.suspended`, `session.resumed`,
  `session.closed`, `turn.started`, `turn.ended`, `request.answered`, `request.retried`, `context.rebased`,
  `compaction.started`, `compaction.activated`, `compaction.abandoned`, `guard.blocked`, and `goal.` followed by `started`,
  `planSubmitted`, `planAccepted`, `planRejected`, `executing`, `verifying`, `committing`, `completed`, `reviewRequired`,
  `commitRejected`, `stalled`, `resumed`, `paused`, `reviewAccepted`, `reviewReturned` or `abandoned`. The totals are `turns`,
  `turnOutcomes`, `requests`, `inputTokens`, `cachedTokens`, `cacheWriteTokens`, `outputTokens`, `reasoningTokens`,
  `requestMs`, `retries`, `retryCodes`, `rebases`, `rebaseReasons`, `cacheLostTokens`, `compactions`,
  `compactionsAbandoned`, `guardBlocks`, `guardTools`, `goalStalls` and `stallReasons`; the counts by key are objects.
- `usage`: `since`, `until`, `total`, and all three breakdowns at once whatever `--by` says: `sessions` (each with `sessionId`,
  `total`, `own` and `subagents`), `days` (`day`, `total`) and `models` (`provider`, `model`, `total`); then `limits`
  (`currency`, `session`, `day`, `spentToday`, `unpricedToday`). A total has `requests`, `freshInput`, `cacheRead`,
  `cacheWrite`, `output`, `reasoning`, `costs`, `unpriced`, `free` and `atMost`; a cost has `currency`, `amount` (a decimal
  string) and `picos` (millionths of a millionth).
- `context explain`: `sessionId`, `requests`, `compactions` (each with `compactionId`, `afterRequest`, `cutSeq`,
  `keptFromSeq`, `summaryRef`) and `ledger`; with `--request`, that request alone in `requests`, `made` (the ledger entries it
  made) in place of `compactions`, and the ledger after it. A request has `number`, `turnId`, `request`, `report` (the text's
  columns by name: `tokensBefore`, `tokensAfter`, `target`, `lowWater`, `fixedTokens`, `protectedMessages`, `leasedTokens`,
  `residentStubTokens`, `headroom`, `overTargetTokens`, `unchangedPrefix`, `rebase`, and `atRung` with `resultStub`,
  `payloadStub`, `thinkingDropped`, `metadataEvicted`, `roundPruned`, `segmentArchived`, `summarised`), `rebaseReason` and
  `instructions` (`file`, `bytes`, `cut`, `digest`). A ledger entry has `messageSeq`, `rung`, `stubDigest` and `artifactId`.

## MCP servers

When you add a server from Settings, AG1 asks before saving a key. If setup stops before registration
finishes, the Host checks for unused setup keys the next time it starts. It keeps keys already in use
and keys you have replaced. If you lose the connection during setup, refresh the server list before retrying.

To register a stdio server from the command line, review the executable, digest and arguments when prompted.

```
ag1s mcp register stdio notes C:\tools\notes-server.exe
```

`ag1s mcp tools notes --workspace C:\code\my-app` starts it contained for that workspace and lists its tools; approve each one you want with its permission and effect, for example
`ag1s mcp approve notes search --permission allow --effect read --workspace C:\code\my-app`. A changed executable or tool description takes the approval
back. A server runs contained, in the tier you registered it in.

### From the catalog

AG1 Sharp ships the curated list GitHub keeps of MCP servers (about 1,100, the best known first), so the directory is never
empty offline. In the desktop, Settings → MCP servers → Discover shows it: search by any word, or pick a category (featured,
runs on this PC, remote, needs no key, recently added). When you open Discover and the copy is the shipped one or a day old,
AG1 Sharp reads the official MCP registry in the background, which lists every published server (about 80,000). You can
keep using the list meanwhile; the line above it says it is updating and how far it has come. The first reading takes about
five minutes, later ones a few seconds, since only the changes are read. It goes on if you close Settings, and Discover
shows the new copy the next time you open it. When AG1 Sharp runs offline, or Windows marks your connection as metered, it
does not start a reading on its own; the line says why, and the refresh button reads it when you want. If a reading fails,
the copy you have stays and the line says so; opening Discover does not try again for six hours, but the refresh button
always does. Servers from a
publisher that lists hundreds of near-identical servers are shown last.

Each row shows the server's own logo when one can be found: the icon its record names, the picture of its GitHub account, or
its website's icon, fetched only for the rows you see and kept on this PC for a month. A server with none shows its initials.
Logos follow your choice of site icons under Settings → Web search: with no icons, nothing is fetched.

```
ag1s mcp search docs
ag1s mcp show io.github.upstash/context7
ag1s mcp add io.github.upstash/context7 --option remote-1
ag1s mcp refresh
```

`show` lists each way to connect: a remote server at its publisher's address, or a package installed on this PC. A package is
installed once, at the exact version the catalog names, into AG1 Sharp's own folder, without running its install scripts. You
choose how it runs with `--access`: `contained` (a sandbox: the session's folder only, no internet) or `full` (your full rights:
all your files and the internet; choose it only for a publisher you trust). A key or token is typed when you add the server,
never on the command line, and kept in the Windows vault. Every server is tested as soon as it is added; each tool still waits
for your approval. `ag1s mcp off <name>` turns a server off without removing it, `ag1s mcp on <name>` turns it back on, and
`ag1s mcp update <name>` adds the catalog's newer version in its place.

## GitHub

```
ag1s github connect
ag1s github status
ag1s github repos
ag1s github access set octo/private-repo none
ag1s github access set "*" read --model local
ag1s github access set acme/site write --class merge=allowed
ag1s github access default --class pushDefault=ask
ag1s github access cap local read
ag1s github activity --repository acme/site
ag1s github activity clear --yes
ag1s github disconnect
```

`connect` signs in with AG1 Sharp's own GitHub app: it shows a one-time code, opens GitHub's page, and waits while you approve
it there. Your password never reaches AG1 Sharp. On GitHub you then install the app on your account (or an organisation) and
choose its repositories; until you do, it can see none, and Settings, GitHub says so with a button to the install page. The
app's sign-in lasts eight hours and AG1 Sharp renews it by itself for six months; after that, or if you revoke it on GitHub,
it asks you to connect again. The app may read and change code, issues, pull requests and workflow runs, and read checks and
commit statuses, in the repositories you chose. It cannot change workflow files, settings, secrets or keys.

When you switch GitHub accounts, reconnect in AG1. Queued requests for the previous account stop.
Review which repositories the new account can access before resuming work.

Other ways to connect sit under "Other ways to connect": the GitHub CLI's own browser sign-in when the CLI is installed
(`winget install GitHub.cli`), or a fine-grained token you paste. Whatever the way, AG1 Sharp keeps its copy of the token in the
Windows vault only, and `disconnect` deletes that copy; it then says where the grant itself is removed on GitHub (uninstalling
or revoking the app, `gh auth logout`, or deleting the token).

When GitHub refuses, you are told why in plain words and what to do next: signed out, an organisation's single sign-on (with
its link), a repository the app was not given (with the page to add it), an organisation that must approve the app, or the
hourly limit (with when it resumes). AG1 Sharp waits out GitHub's limits instead of retrying.

`access` is how far models may reach your repositories: Blocked (`none`), Read only (`read`) or Read and write (`write`), as a
default for all of them, and as rules for one repository (`owner/name`), all of one owner's (`owner/*`), one model, local models
or cloud models. A new connection starts at Read and write for every model. The rule that names a request most exactly decides
it; of two equally exact, the stricter wins. A model that asks for more is told your settings do not allow it.

Under Read and write, each kind of write has its own setting, `allowed`, `ask` or `off`, changed with `--class kind=setting`:

| Kind | Starts as |
|---|---|
| `comment`: comment and open issues | allowed |
| `pullRequest`: open and update pull requests | allowed |
| `push`: push to its own branches | allowed |
| `merge`: merge and close pull requests | ask |
| `workflows`: re-run a workflow run's failed jobs | ask |
| `pushDefault`: push straight to the default branch | off |
| `forcePush`: force push (never to the default branch) | off |

AG1 Sharp never deletes branches or tags, creates repositories or gists, or changes settings, secrets, keys, webhooks,
collaborators or visibility: the Host refuses any such request before it is sent. A cap (`access cap local|cloud
none|read|write`) is never more than that for the models on this PC or for cloud models, whatever a rule says; a rule can only
lower it. An access file from before 2026-12-03 is moved to the new form the first time it is read, without losing a rule; its
old copy is kept as `github-access.v1.json`.

`activity` lists what models did on GitHub, newest first, with the chat, model, repository, result and link (`--repository`,
`--model`, `--limit`); it keeps the last 2,000 entries, and `activity clear --yes` empties it for good. Only you can clear it.

### What a model can do on GitHub

A model has one `github` tool. It reads repositories, files, issues, pull requests with their conversation, reviews and line
comments, checks, workflow runs and the end of a failed job's log around its first error; it opens and comments on issues,
changes their labels, assignees and state, opens pull requests (as drafts unless told otherwise), updates them, marks them
ready, replies to review comments, asks for reviewers, closes, reopens and merges them, re-runs a run's failed jobs, and waits
for checks to finish (at most ten minutes). It never approves a pull request and never starts a workflow: there is no such
action. What people wrote on GitHub reaches the model without hidden HTML comments, zero-width or direction-changing
characters, and an author without write access to the repository is marked `(no write access)`.

`push`, `fetch`, `pull` and `clone` use git without your git ever touching GitHub: the folder's git runs in the sandbox,
which has no network, and AG1 Sharp itself talks to github.com. A push shows what it sends when it asks: the branch (and
whether GitHub names it the default branch), the commits with their subjects, and the files changed. It only adds commits; a
force push runs only when your settings allow it, and only if the branch is still where it was just read. Branches are never
deleted and tags never pushed. When GitHub refuses (a protected branch, a ruleset, a workflow file, a file over 100 MB, a
private email address), you are told why and what to do. AG1 Sharp's app has no permission to change workflow files, so a push
that changes one is refused by GitHub; take that change out of the branch, or push it yourself. A clone links the folder to the
repository, so `push` then needs no repository named. Commits made in the sandbox carry your git name and email, or, when you
have none set, your GitHub name and no-reply address (`ID+login@users.noreply.github.com`).

A failed job's log is read from GitHub's log storage, `productionresultssa*.blob.core.windows.net` or
`*.actions.githubusercontent.com`, and from nowhere else, without your token. AG1 Sharp sends at most one changing request a
second and waits as long as GitHub's `retry-after` asks.

Settings, GitHub has three switches under "Guards and commits":

- "Ask before a model writes to another repository after it has read outside content", on. Once a chat has read something from
  outside (an issue, a web page, a tool's answer), a write to a repository other than the folder's own asks first. Off, Full
  access no longer asks; Standard still does.
- "Add the model as co-author on commits it makes", off. Kept for a later version: nothing adds the line yet.
- "Commands run with my full rights may use my own git and GitHub CLI sign-in", off. A command you let run with your full
  rights then finds no GitHub sign-in in git or the GitHub CLI, and is told to use the `github` tool. This is a seat belt,
  not a wall: such a command still runs as you and can read your files, so only allow commands you would run yourself.

If you add GitHub's own MCP server while GitHub is connected, its review says that it is a second way into the same
repositories, with its own sign-in and without these rules.

## What the sandbox allows

The following limits apply to a sandboxed command or a local MCP server configured for contained access.
They do not apply to commands you approve to run with your account permissions, direct shell commands and
jobs in Full access, or MCP servers configured for full rights. A remote MCP server runs on its own host.

- It can read the granted folder and, when the session may change it, write there and in a scratch folder of its own. It
  cannot read your other files, your keys or your browser's data.
- It has no network. Run `dotnet restore` or `npm install` yourself (`git` with GitHub goes through the `github` tool); a build then uses the packages already on
  this PC once you grant their cache.
- It can use a compiler or runtime only when its folder is granted. `ag1s toolchain detect` lists the installs and package
  caches it found and whether each can be granted; `ag1s toolchain grant <dir>` grants one after asking you. A folder that holds
  credentials is refused. Folders under Program Files are never changed: they are granted only when Windows already lets
  sandboxed programs read them.
- Builds run on one node and without build servers, because a sandboxed program cannot make the named pipes they use; a
  .NET test project is run directly instead of through `dotnet test`'s pipes.
- A Node whose libuv is older than 1.53 cannot start a child process with a pipe in the sandbox: it would hang. There, Node's
  synchronous forms (`spawnSync`, `execSync`, `execFileSync`) still work, as does a child that needs no pipe; the others
  (`spawn`, `exec`, `execFile`, `fork`, and `node --test` unless its test isolation is off) are stopped at once with an error that
  says so. A synchronous child whose command redirects a stream (`2>&1`, `>nul`, `>file`) does run, but its exit code is lost
  there, so Node reports an error in place of its result. Either way the command can run again with your full rights, as the
  access level allows (above). A Node with a newer libuv is left as it is.
- PowerShell's `Remove-Item`, `Rename-Item` and `Move-Item` refuse a path relative to the folder with "Access is denied" in the
  sandbox, though the change is allowed; with the full path they work. The agent is told so.
- A goal's build and test checks always run in the sandbox and are never run again with your full rights. A check that needs
  what the sandbox blocks fails, even when the same command passed in a run with your rights.
- It runs on a desktop of its own, so it cannot read your screen or hook your keyboard.
- If Windows says it has no room for another sandboxed program (it keeps a table that fills after very many test runs), the
  command is not run and you are told; signing out or restarting Windows clears it.

## Privacy

- The chosen model receives your prompts, context and tool results. These can include project files. If you choose
  a local model, network features such as GitHub, MCP, web tools and downloads can still contact other services.
  Review the permissions of tools, commands and servers before using them with sensitive files.
- [Image edits](#create-and-edit-images) can send the prompt, the entire working image and any selection
  to your image provider. Your chat provider can also receive attached photos. Choose **Local image** directly
  to use a trusted local renderer without sending your photo to a hosted chat model.
- `web_search` sends the search words to DuckDuckGo (`html.duckduckgo.com`, then `lite.duckduckgo.com`) and, when DuckDuckGo
  cannot answer or the question is about something recent, to Bing (`www.bing.com`). With a Brave Search key you added under
  Settings → Web search, Brave (`api.search.brave.com`) is asked first; the key stays in Windows' credential store and is sent
  to Brave alone. `web_fetch` reads only the page it was given.
- Site icons: when the desktop shows a web page the agent used, it asks the Host for that site's icon. By default the Host asks
  the site itself (its `favicon.ico`, or the icon its home page names), so no other service learns which sites you read; the
  site sees one request for its icon, as when a browser shows it. You can choose DuckDuckGo's icon service instead
  (`icons.duckduckgo.com`, told the site's name and nothing else) or no icons at all under Settings → Web search. Icons are
  kept on this PC for 30 days. The agent's own fetches and searches never ask for icons, and an offline Host asks nobody.

## Where things are

- The program: `%LOCALAPPDATA%\Programs\AG1Sharp`.
- Your data, sessions and journal: `%LOCALAPPDATA%\AG1Sharp`.
- The Host's log: `%LOCALAPPDATA%\AG1Sharp\logs\host.log`, and why it last failed to start, if it did, in
  `last-start-error.txt` beside it. `ag1s host logs` shows both. A desktop that cannot reach the Host says so and points here.
- Local models' settings and backends: `%LOCALAPPDATA%\AG1Sharp\local`; downloaded models: `%USERPROFILE%\models`.
- If the journal is damaged, the Host still starts and shows your sessions read-only, and says so. With the Host stopped,
  `ag1s-journal salvage` rebuilds the journal up to the damage and keeps the damaged file in `backups`. Before a new version
  changes the journal format it keeps a copy in the same folder.
- When upgrading from 0.1.0 to 0.1.2, AG1 updates the journal on first use so it can distinguish usage
  from answers, summaries and other calls. Version 0.1.0 cannot open the upgraded journal. Keep the
  pre-upgrade backup if you plan to switch back. It only contains work recorded before the upgrade.
- The source code and its tests: `src/` and `tests/`.
