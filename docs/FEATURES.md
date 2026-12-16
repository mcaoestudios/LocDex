[LocDex home](../README.md) · [Screenshot tour](SCREENSHOTS.md) · [Technical guide](ARCHITECTURE.md) · [Windows computer use](COMPUTER-USE.md)

# Using LocDex

LocDex has two working modes and separate libraries for imported conversations. Use the selector at the top of the sidebar to change what appears there. Opening a history entry lets you read it before deciding whether to give any of it to a model.

## Chat and Code

| Choose | When you want to… |
| --- | --- |
| **LocDex Chat** | Ask questions, paste a screenshot, draft text, speak to a model or request research without selecting a project. |
| **LocDex Code** | Give a model a working folder, discuss changes, run approved tools and keep decisions with a project. |
| **Temporary chat** | Work without adding a regular saved conversation. Temporary chats are text-only and skip shared transcript recall. |
| **Imported history** | Read and search previous work separately from the LocDex chats you create from it. |

### Organise your work

- Add one or more source folders to a project and choose the primary working folder. Pin projects and chats, move them into sections and drag them into your preferred order.
- Right-click a chat to rename, pin, mark read or unread, open another window, move, branch, share, copy, archive or permanently delete it. Branch from the latest reply or an earlier message to explore a different approach. Review the text before sharing.
- Right-click a project to edit its folders, move it into a section, open Explorer, mark chats read, archive chats or remove the project from the sidebar.
- Restore archived conversations from Settings. Permanent deletion asks for confirmation. Earlier exports, backups and source histories may still contain copies.
- Search across chats or find text in the current conversation. Jump back to the latest reply after scrolling up. Middle-click to pan a long conversation.
- Choose a startup mode, accent colour, compact sidebar, menu visibility, text size and send shortcut. Save custom instructions and insert them from the composer.

### Compose and compare

Attach UTF-8 text, or send PNG, JPEG and WebP images to a model with vision support. Use the attachment menu, drag and drop or paste a picture. Dictation leaves the draft editable. [Voice conversation](ARCHITECTURE.md#the-voice-pipeline) takes turns speaking and listening.

Switch models while keeping the conversation, project, draft, tabs and permissions. A switch requested during generation can wait for active work to finish. Cancel a queued switch from the model menu. Other apps using the same server may also see the model change.

### Steer or queue a follow-up

While LocDex is replying, start typing or add an attachment. **Stop** changes to **Send**. Click **Send** or press your normal send shortcut to choose what happens next. Cancel keeps your draft. Once the message is submitted, **Stop** comes back while the model is still working.

- **Steer** redirects the current task. LocDex keeps any partial answer and restarts the local model request with your instruction. A tool already running can finish. Its result stays in context and a new request for desktop control needs fresh approval.
- **Queue** waits for the reply to finish. You can drag messages into order, edit or remove them, or choose **Steer** on a waiting message to use it now. Each chat has its own queue, shared with its detached window. Side chats have independent queues.
- **Stop** or a failed reply pauses the remaining queue. Choose **Resume** when ready. Saved chats reopen with their queues paused. Temporary and side chats keep pending messages in memory only.

**Settings → Chat & files → Follow-up behavior** defaults to **Ask every time**. You can choose **Steer** or **Queue** as the default instead. **Ctrl+Enter** queues directly when the default is Ask or Steer, and steers when the default is Queue. Both Ctrl+Enter send preferences use **Ctrl+Shift+Enter** for this alternate action. **Shift+Enter** adds a line.

### Tabs, windows and Summary

Use **Show tabs** to open a pane beside the conversation. Hide the pane without discarding its tabs. Search for a file or enter a URL, choose launcher shortcuts or restore the default four. Expand the pane to full view, cycle between tabs or reopen a closed tab.

| Tab | Behaviour |
| --- | --- |
| Side chat | Explore a question separately and bring text back into the main composer. |
| Terminal | Open Windows Terminal in a separate window at the working folder. Commands you type there are outside LocDex's tool approval flow. |
| Page | Draft notes, copy them or save as Markdown or plain text. |
| Files | Browse the working folder and open a file for inspection. |

Detached chats have their own drafts, attachment controls, streaming replies and stop buttons. Detached Code chats can handle project file and command requests without replacing the current conversation. They use the default approval mode when another chat is active. Browser and computer-use requests may ask you to continue in the main workspace.

Open **Summary** to inspect the goal, progress, specialist reports, outputs, sources and attachments. Preview generated files, request a review of session changes or save a local summary. Pin the panel across chats. Expand a reply's work log to see recorded steps, timings and any reasoning text the backend returned. LocDex cannot display private model state the backend did not send.

## Bring your history

Connect sources during setup or in **Settings → Imports & migration**. Use the sidebar selector to keep the source libraries separate.

| Source | Bring in | Continue in |
| --- | --- | --- |
| Codex | Local history databases in the selected Codex home, commonly `%USERPROFILE%\.codex` | Chat or Code |
| Claude Code | Local session logs in the selected Claude configuration folder | Chat or Code |
| ChatGPT | A ZIP or JSON conversation export | Chat |
| Claude | A ZIP or JSON conversation export | Chat |

For a conversation that spans months, choose **Entire conversation**, **Last 40 messages** or **Custom range**. Enter the first and last message numbers or drag across their numbered handles. Confirm the folder before continuing in Code. LocDex saves a new continuation, so you can return to the source and choose another range later.

### Choose what to copy

| Migration mode | What happens |
| --- | --- |
| **Hybrid** (recommended) | Keep a local history copy and read approved project information from the connected working folder. |
| **Live project access** | Refresh history into the current session. Continuing a conversation explicitly saves the selected messages. |
| **Full migration** | Review the storage estimate before duplicating history for local use. Allow extra space for temporary files and any exact backups. |

Set global defaults or override a single project. These controls govern access to migration material.

| Default | Categories |
| --- | --- |
| On | Conversation history, recorded decisions and explanations, outstanding work and known issues from conversations |
| Ask | Source code, file changes and diffs, terminal commands and results, available subagent reports, project structure and architecture, Git history and branches, uncommitted changes, searchable project memory |
| Off | Automatic project memory refresh and permission to modify project files |

A transcript only contains what the source recorded. A patch mentioned in chat may differ from the current file. Connect the working folder and allow the relevant reads to compare them. Keep a separate backup of your repository.

**Originals stay in place by default.** Where exact copies are available after full migration, the separate removal action applies to one verified original history file or export. It asks twice, with the confirmation buttons changing sides. A changed, missing or busy file can block removal. Deleting an original can break history in its source app.

### Keep history current

Use the sync action beside a source in the sidebar selector. For connected Codex and Claude Code histories, choose checks at startup, when opening a library or chat, or every 1, 5, 15, 30 or 60 minutes. Choose **Off** to disable the interval. Changed-only processing skips unchanged transcripts. Automatic sync skips projects that need approval.

ChatGPT and Claude exports are snapshots. Select a newer export to see later messages. Refreshing the history library and appending messages to a saved LocDex continuation are separate actions. Review additions before bringing them into your working conversation.

## Memory and context

- **Project notes** hold decisions you want to write down yourself. Optional project learning captures short rules and preferences from your own messages after successful replies. Exclude an individual chat or forget learned preferences without erasing the chat.
- **Searchable project memory** can include authorised project evidence. Inspect the connected folder, search saved material and clear it from the migration settings.
- **Shared transcripts** let regular Chat and Code conversations recall matching excerpts across projects. Export one retained chat or a whole project to shared memory. LocDex creates a dated project folder and a numbered text file for each complete retained conversation. The newest exported copy is used for recall. Turn recall off under **Settings → Memory** if projects should stay separate.
- **Semantic recall** asks the selected local model for related search terms. Exact search still works when this option is off.
- **Long conversations** can exceed a model's context window. LocDex can summarise earlier exchanges and include recent turns within the available budget. Summaries can omit details. The full saved conversation remains readable. Context and prompt-cache circles below the composer show available usage information.

## Coding and Git

A model that supports tool calls can list and read files, write changes, run PowerShell commands and request research. Inspect recorded output and file changes in the workspace. Supported edits offer **Undo edit** and **Reapply edit** after confirmation. LocDex checks the expected file contents first to avoid overwriting intervening changes.

Directory listings return up to 750 entries at a time. When more entries remain, the model receives the next offset for the same folder. Long names can fill a page sooner. The page ends at a complete filename.

Use specialists for a focused second pass. **Reviewer**, **Explorer**, **Planner**, **Tester** and **Troubleshooter** have read-only roles. **Coder** asks before each edit. **Test runner** asks before each sandbox command. Tests may change project files. Roles use the selected local model and report back to Summary.

Setup checks for Git for Windows. Open **Settings → Git** to install Git if needed, clone a repository or sign in to GitHub.com through Git Credential Manager in your browser. LocDex uses the credential manager for the GitHub API and keeps the token out of your workspace. Sign-in can also be used by other Git clients on this PC.

In a Code project, choose **Open Git**. Only open trusted repositories. Git hooks and filters can run code.

| Tab | Actions |
| --- | --- |
| Changes | Initialise a repository, set a repository-specific commit identity, check status, inspect diffs, stage or unstage a file by relative path and review a staged commit. |
| Branches | Inspect history and worktrees, switch or create branches and add a worktree. |
| Remotes | Clone to a new folder, list or configure remotes, fetch, pull a clean branch by fast-forward or push the current commit to the same branch name. Use HTTPS or SSH for GitHub, GitLab, Bitbucket or a self-hosted server. Configure credentials or SSH keys through Git. |
| GitHub | List the first page of open issues or pull requests, open a pull request from a pushed branch, create an issue, comment by number and close or reopen issues. GitHub.com account access and repository permissions are required. |

**Draft commit with AI** uses staged changes. **Draft PR with AI** compares the current branch with a fetched target branch. Review sensitive diffs before sending an excerpt to the selected local model. The model fills editable fields. Committing and publishing are separate actions with confirmation. Remote actions use the network and can disclose history, author details or submitted text.

## Permissions

Project access applies to the current Code chat. Leaving the chat resets elevated access. Migration restrictions and computer-use approval are separate.

| Mode | What it permits |
| --- | --- |
| Ask for approval | Routine sandboxed project reads, edits and commands can proceed. Exceptions prompt you. Sandbox access can still change or delete project files. |
| Approve for me | A separate tool-free request to the local model reviews eligible exceptions such as a search you explicitly requested, a qualifying HTTPS link or a new external text note. Other exceptions and uncertain decisions come to you. |
| Full access | Project commands and file operations can run with your Windows user's access, including network access. Use only for trusted work. |

**Remember my choice** can reuse explicit Allow or Deny decisions for identical eligible requests in the current chat. Clear them in **Settings → Agent tools**. Leaving the chat or changing permissions clears them too. Computer control always requires a separate task approval.

## Research and computer use

Enable **Web research** under **Settings → Web & browser**. The composer shows the web research setting separately from browser automation. A capable model can search the web, search for images and read HTTPS pages. LocDex limits recognised web lookups in Code to these tools.

Choose **Web → Allow for this chat** below the composer to allow searches and HTTPS page reads across sites without repeated approvals. **Web · Allowed** stays with the saved chat across replies, steering and restarts. Follow-up pages stay in the background unless you chose **Show tabs**. New chats and branches start independently. Moving or archiving a chat clears its grant. Turning off **Web research** clears all chat grants.

To revoke the chat grant, open **Web · Allowed** and select **Ask for approval** (or **Use project permissions** in higher project access modes). When prompted, **Allow for this reply** covers follow-up searches and pages until the next instruction. **Allow once** covers a single request. Web approval grants no file, command or desktop access. Search providers receive queries and sites receive page requests.

For **Longer research**, choose **Background** or **Show tabs**. With **Ask**, tick **Show follow-up pages in tabs** in the approval dialog to follow along. Review sources in the workspace. Sign-in, consent and submission stay with you.

When a site needs input, **Show website** reopens its tab. **Answer with what you have** or closing the research tab ends browsing and lets the model finish from the sources already available. **Stop** cancels the whole reply. Expand the activity details to review what ran.

The browser automation preference is separate. The built-in research tools cover search and page reading. For interaction with open Windows apps, see [computer use](COMPUTER-USE.md).

In Code, approve desktop access for one reply to let a capable model inspect windows and accessibility controls, invoke buttons, enter text, click, drag or scroll. Vision models can inspect a window screenshot. A separate pointer and edge highlight show activity. **Esc** cancels further work when the shortcut is available. It cannot reverse completed actions. Approval covers all open applications during that reply. Keyboard focus and application support affect what works.

## Monitor and background work

On the installer’s **Backend folders** page, grey paths are suggestions. **Detected** means setup found a supported launcher. For Basalt, choose the directory containing `basalt.exe` or `bin\basalt.exe`. For Strata, choose the folder containing `Strata.exe`, `strata-desktop.exe` or `serve\server.py` with a supported Python runtime. Setup also recognises version folders. LocDex checks the service and its model list separately. You can skip this step and return to **Settings → Models** later.

Open the monitor beside the chat. Available readings depend on the selected backend, drivers and sensors.

| Group | Readings and controls |
| --- | --- |
| Hardware | CPU and GPU usage and temperature, GPU power, RAM and VRAM |
| Inference | Prompt progress, last prompt, queue, tokens per second, cache hits, server context and session tokens |
| Activity | Successful and failed jobs, active tasks, specialists and LocDex working set |
| Controls | Start AI, stop a verified local server and control ESP when supported. Green means on and white means off. |

**Settings → Models → ESP** and the built-in monitor control the same backend setting. No separate monitoring app is needed. Changes affect all clients of the selected model. Live switches apply on the next reply. If the backend needs a restart, LocDex asks first and reloads the model. Either way, keep using the same Chat or Code thread.

**Start AI** appears when the selected server is offline. A server with no model loaded is still running. If you see **Running externally**, click the red **Stop AI** beside it. Check the server and port before confirming. This disconnects other clients and clears the live cache. Once the server stops, click **Start AI** to run it through LocDex.

Wait for active and queued jobs to finish. If LocDex cannot verify the external server, stop it in its original app and click **Refresh**. **Force stop** is only available for a server LocDex started. Use it only if the server is stuck, as it can interrupt work and lose unsaved replies. Hover over **ESP** for restart instructions and reselect the model if needed.

For compatible Qwen4-35B-A3B profiles launched by LocDex, ESP starts off. If the engine reports control-vector support but has no live switch, LocDex offers to download a [third-party projection](https://github.com/cxfcxf/qwen4-35b-cvec), verify its SHA-256 and restart the idle backend. This can reduce safety refusals and change answer quality. It has no guaranteed speed benefit. LocDex remembers each model separately and uses a temporary launch profile. It leaves the original profile and model weights unchanged. Externally started engines without a live switch, incompatible models and conflicting vector settings are unsupported.

LocDex stays on the Windows taskbar when minimised by default. To hide it from the taskbar, turn on **Settings → General → Minimise to tray** and use the LocDex icon by the clock to restore it. Tasks keep running either way. Use Tasks to visit or stop an individual job. Approval notifications draw attention to decisions that need you. Configure completion, failure and timeout notifications, save sounds and task timeouts. Waiting for approval counts toward the task timeout.

## Updates

LocDex checks GitHub for a newer public release once each time you launch the app. This works even when the AI server is offline or an older workspace had checks turned off. GitHub receives a request for the latest release with the LocDex version. No workspace data is included. If you're offline at startup, use **Check GitHub** when you're back online or wait until the next launch.

A newer version appears in the lower-right corner without interrupting your chat. **Show release notes** expands the GitHub release details. **Remind me later** brings the same card back after an hour without contacting GitHub again. Dismissing hides that version until you restart or manually check again. In **Settings → Support & updates → Updates**, you can check immediately or choose an optional local installer folder.

**Update** downloads the unsigned installer from GitHub and verifies its size, SHA-256, product and version. You can cancel or retry the download. When verification finishes, use **Open folder**, save your work and close LocDex before running setup. A local installer card opens the folder you selected. Check the source of any local installer yourself. Basalt and Strata updates remain separate.

## Backup and recovery

Choose **Settings → Device storage → Back up workspace**. LocDex copies saved chats, settings, attachments, retained history and its memory into a new unencrypted folder. Keep the entire folder and its verification manifest private. Back up your actual projects, models and external applications separately.

**Restore workspace** verifies the files and prepares a separate workspace for the next launch. Automatic engine startup, history sync, web tools and local installer folder checks start disabled in the restored copy. The app still checks GitHub for releases. Review permissions and reapprove trusted launchers. You can switch back to the original from Device storage. Verification detects changed files, but anyone who can replace the backup and manifest could change both.

## Keyboard shortcuts

| Keys | Action |
| --- | --- |
| Ctrl+N / Ctrl+Shift+N | New chat / new temporary chat |
| Ctrl+K / Ctrl+F | Search chats / find in conversation |
| Ctrl+Shift+P | Open the command menu |
| F3 / Shift+F3 | Next / previous match |
| Ctrl+T / Ctrl+Shift+T | New content tab / reopen closed tab |
| Ctrl+Tab / Ctrl+Shift+Tab | Next / previous tab |
| Ctrl+Shift+F | Toggle full view |
| Ctrl+O | Open a project folder |
| Ctrl+Alt+R / Ctrl+Alt+P | Rename / pin or unpin the current chat |
| Ctrl+U | Attach files |
| Ctrl+Shift+D | Start or finish dictation |
| Ctrl+Shift+A | Archive chat |
| Ctrl+, | Settings |
| F10 | Open the menu |
| Esc | Cancel dictation, end a voice conversation or stop active computer use |
