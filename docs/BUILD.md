# LocDex for Windows x64

LocDex runs on Windows x64 and connects to a separately installed Basalt or Strata model server. No inference engine or chat model is bundled, so install and configure the backend on its own. Choose it under Settings → Models and use the official GitHub release links to install or update the engine.

## Follow-up messages

Start typing or attach a file while LocDex is replying. Stop changes to Send. Press Enter or click Send to choose Steer or Queue, and Cancel keeps the draft. Once the message is submitted, Stop returns while the reply continues.

Steer redirects the current task. LocDex restarts the local model request with the new instruction, keeps partial text and preserves completed tool results. An action already running can finish. Desktop control needs fresh approval after a steer.

Queue waits for the reply to finish. Edit, reorder or remove pending messages, or steer with one of them now. Stop and failed replies pause the queue. Reopening a saved chat requires Resume before pending messages can run.

Each conversation has its own queue, shared across the main and detached windows, while side chats have separate queues.

Under Settings → Chat & files → Follow-up behavior choose Ask every time, Steer or Queue. Ctrl+Enter queues directly or steers if Queue is the default. With a Ctrl+Enter send preference, use Ctrl+Shift+Enter for the alternate action.

## Starting an AI engine

Setup looks for Basalt and Strata in common installation folders. Use **Browse** to select a different program folder or **Skip for now**. LocDex checks again when it opens. You only need one backend. Set model folders separately in **Settings → Models**.

Connect to a running local service or find a supported Basalt or Strata installation, including versioned and portable layouts. Review a detected server profile, choose from multiple matches or browse for your own. Approve the startup paths once before automatic launch. Engine downloads and model configuration remain separate.

Troubleshooting covers occupied ports, missing dependencies, invalid profiles and startup failures. Automatic startup leaves external servers alone. The red **Stop AI** action requires explicit confirmation and a verified idle server in the current Windows session.

LocDex checks newer Basalt version folders for the same relative profile and loopback port. Review the updated paths in Models before launching a changed configuration. The model menu and visible monitor refresh from the running server. Pending profiles show a separate count until approved.

LocDex checks for stable Basalt releases at startup and shows an update card at the bottom-right. **Install Basalt update** stops the idle Basalt server, verifies and installs the release, migrates its profile, and restarts Basalt and LocDex. The active installation path stays the same. It preserves model files, user profiles and preferences, and keeps exactly one previous installation for rollback. The next update replaces that rollback copy. If installation or startup fails, LocDex restores the previous engine and settings. An interrupted update is recovered when LocDex opens again.
## Prepared agent integration

The next build includes the [agent workflow integration](INTEGRATION.md), with source retrieval, durable-memory connections, lead-owned specialist acceptance, command hosts and context recovery. These changes await compilation and user validation. PTY support remains deferred. The optional shared supervisor and external integrations are separately configured.

## Model server controls

For an external server, choose the red **Stop AI** button and review the server details before confirming. Wait for active and queued work to finish. Stopping disconnects other clients and clears the live cache. Choose **Start AI** to run the server through LocDex.

The monitor and **Settings → Models** show ESP availability. Supported live switches apply on the next reply. For compatible LocDex-managed Qwen4 profiles, an optional download may reduce refusals and change answer quality for all clients. LocDex verifies the file and asks before restarting the server. Keep the same chat.

Set separate Basalt and Strata installation paths with up to four model folder shortcuts per backend. Switch only to models advertised by your server. If a direct model file was in use before, choose a JSON server profile in Settings → Models.

Check server capabilities and hardware readings. Optionally restart an approved launcher after a crash. Interrupted prompts and tools are never replayed automatically. Temperature readings depend on the sensors available to Windows.

## Code, Git and GitHub

Handle project file and command requests in detached Code windows. Browser and desktop actions still use the main workspace.

Setup checks for signed Git for Windows. LocDex checks the executable and its publisher before running Git. Open Settings → Git to clone, initialise, stage, unstage, inspect diffs, commit, manage branches and worktrees, fetch, fast-forward or push. HTTPS and SSH remotes include GitLab, Bitbucket and self-hosted Git.

Sign in to GitHub.com through Git Credential Manager. Review open items, create pull requests and manage issues. Draft commit messages and PR descriptions with the selected local model before publishing.

## Setup on a new PC

The transparent logo appears for three seconds on launch. Minimising keeps LocDex on the taskbar by default. To use the notification area instead, enable **Minimise to tray** under **General**.

Use **Settings → Web & browser** to enable research. From the composer, choose **Allow for this chat** to keep researching across replies. Permission to search and read pages is separate from browser automation, computer use and shell commands.

Setup checks CPU, graphics and sensors directly, even without a running AI service. The live monitor still uses available backend readings. Minimized windows request an approval notification even while Windows is still changing focus.

Setup flags missing Visual C++ x64 files for speech and missing Microsoft Edge WebView2 for research. Recheck these in Settings → Help → System status and get missing components from Microsoft. Web research requires WebView2, and backend hardware, drivers and model requirements vary.

Dictation can use an installed Windows speech recogniser if the Whisper requirements are missing. Spoken replies use Kokoro and need the Visual C++ runtime.

## Local file protection

LocDex verifies its sandbox executable before each use. Private workspace files, attachments, migration copies and updates have additional path checks. Use ordinary local folders for private data. LocDex may refuse linked folders or files. Keep a verified backup before changing where you store your work.

## Backups

Back up saved chats, attachments, history, settings and project memory from Settings → Device storage. Backups are unencrypted, so restore trusted backups only. Restores open separately on the next launch.

## Installing and updating

LocDex checks GitHub once at startup. When a newer public release is available, use the card to read the release notes, set a one-hour reminder or download the installer. LocDex verifies the download size, SHA-256, product and version. You choose when to run setup. Earlier versions with checks disabled need a manual update to v0.25.1 or later.

Save your work and close LocDex first. The installer is unsigned and includes the .NET desktop runtime plus Whisper and Kokoro speech assets. Compare the downloaded .exe SHA-256 digest with the supplied .sha256 checksum file before running setup, and see the repository README for verification instructions. Neither the developer's local monitor nor an external project index is needed.

## What has been tested

Earlier checks ran on one Windows PC. They covered isolated setup, repair and uninstall profiles, a fresh workspace, synthetic hardware, missing runtimes, local speech, UI flows, simulated streaming requests, test servers for both engines and local Git repositories with simulated GitHub requests. One pass covered 25 focused follow-up checks and 440 broader UI checks.

Live model inference and behaviour, GitHub browser login, other physical PCs and individual hardware sensors were left for further testing.
