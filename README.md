<p align="center">
  <img src="Assets/LocDex.png" width="88" height="88" alt="LocDex logo">
</p>

# LocDex

**Bring your ChatGPT, Codex and Claude history to models running on Basalt or Strata.**

LocDex is a lightweight Windows app for local AI, coding, voice and Computer Use. Pick up an entire conversation or select the few messages that explain a decision. Your original chat stays available for reference.

**8 local voices** · **No ChatGPT or Claude subscription required**

Previous release measurements recorded a 175 MiB download and 133 MiB idle RAM. The [prepared agent integration](docs/INTEGRATION.md) is unbuilt and its resource use has not been measured.

Read old chats, organise projects and dictate a draft before you load a language model. LocDex runs natively on Windows. Your model runs separately through [Basalt](https://github.com/jesdga95/basalt) or [Strata](https://github.com/Niko1221/Strata) and needs additional RAM or VRAM. [See how we measured memory and CPU use](docs/ARCHITECTURE.md#idle-memory-and-cpu).

[Download for Windows x64](https://github.com/mcaoestudios/LocDex/releases/latest) · [Bring your history](docs/FEATURES.md#bring-your-history) · [Screenshots](docs/SCREENSHOTS.md) · [Computer Use](docs/COMPUTER-USE.md) · [Explore the features](docs/FEATURES.md) · [Build details](docs/BUILD.md) · [How it works](docs/ARCHITECTURE.md) · [Report an issue](https://github.com/mcaoestudios/LocDex/issues)

![LocDex Code with the Trail Atlas project, a coding conversation and a Summary panel showing progress, a reviewer and two output files](docs/screenshots/code.png)

*LocDex Code with Summary open. All screenshots use fictional projects, conversations and task results.*

## New in [v0.25.2](https://github.com/mcaoestudios/LocDex/releases/tag/v0.25.2)

- **See new releases at startup.** LocDex checks GitHub once each time you launch the app. Read the highlights in the lower-right corner, snooze the reminder or download the verified installer when ready. [How updates work](docs/FEATURES.md#updates)

If you have an older version with GitHub checks turned off, install this release once from [Downloads](https://github.com/mcaoestudios/LocDex/releases/latest). Future releases will appear at startup.

### Also in the 0.25 series

- **Inspect a window and act in one request.** Computer Use keeps button IDs across screenshots of the same window. One approval covers the task, with an option to include sensitive actions. [Computer Use](docs/COMPUTER-USE.md)
- **Explore larger folders.** Models can list up to 750 entries per page. LocDex tells the model how to continue when more files remain.
- **Find your backend during setup.** Check the detected Basalt and Strata folders, browse to a portable copy or skip this step. LocDex checks again when it opens.
- **Restart a shared server through LocDex.** When you see **Running externally**, click the red **Stop AI** button and confirm which idle server to stop. This clears its live cache and disconnects other clients. Click **Start AI** to run it through LocDex.
- **Control ESP from the monitor.** Supported live switches apply to the next reply. Compatible Qwen4 profiles can use an optional projection that may reduce refusals and change answer quality. LocDex asks before downloading it or restarting the backend. [ESP and server controls](docs/FEATURES.md#monitor-and-background-work)
- **Keep researching in one chat.** Allow web access for one request, a reply or the chat. Browser automation, desktop control and commands have separate permissions. [Research controls](docs/FEATURES.md#research-and-computer-use)
- **Keep LocDex on the taskbar.** Minimising keeps work running. Hiding the window in the notification area is optional. The new launch screen shows the transparent LocDex logo for three seconds.

## Why we built LocDex

Switching models shouldn't mean explaining months of work all over again. The conversation that explains *why* a project works a certain way may be in one app, the code in another folder and the next steps buried in an old reply.

### Continue an old conversation with your local model

- **ChatGPT and Claude** — Import a ZIP or JSON export, find a conversation and continue it in LocDex Chat.
- **Codex and Claude Code** — Connect your local history folders, sync new messages and continue in Chat or Code. In Code, choose the working folder and decide which project files the model can read.

**Imagine a 1,350-message project.** You remember changing the design around message 250. Choose **Continue in Code**, drag across messages 250–380 and confirm the project folder. Now ask your local model a question that depends on both the old conversation and today's code.

> We agreed that interrupted map downloads should resume. Check the current code against that decision. Which cases are still missing tests?

![LocDex selecting four messages from a Codex conversation to continue in Code](docs/screenshots/history.png)

*In this short example, only messages 3–6 go into the new chat. You can return to the original and start another conversation from a different range.* [Compare migration options →](docs/FEATURES.md#choose-what-to-copy)

## Computer Use on Windows

**Let your local model try the interface you just built.** Open your app, select a tool-capable model in **LocDex Code** and try a prompt like this.

> In my open test app, use the computer to find and open Settings. Tell me which options are available. Leave the settings unchanged.

Watch the LocDex pointer move to the controls it uses. With a vision model, you can also resize your app and ask it to check a window screenshot for overlapping labels or buttons cut off at the edge.

**Allow for this task** covers all open apps for one reply, even in Full access mode. Close private windows before approving. Press **Esc** to stop further actions. Completed actions stay in effect. [See supported controls and limits →](docs/COMPUTER-USE.md)

## Switch between your libraries

Open the menu at the top left to switch between LocDex Code, LocDex Chat and your four history libraries. The arrows beside Codex and Claude Code refresh connected histories. Beside ChatGPT and Claude, they let you choose a newer export.

![Open sidebar selector showing LocDex Code, LocDex Chat, Codex history, Claude Code history, ChatGPT history and Claude history](docs/screenshots/libraries.png)

[See how to select messages, continue in Code, open tabs and talk to a local model →](docs/SCREENSHOTS.md)

## What you can do

| In LocDex | What it lets you do |
| --- | --- |
| [**Computer Use**](docs/COMPUTER-USE.md) | Let a tool-capable local model inspect open Windows apps, click buttons, fill in fields, use keyboard shortcuts, drag and scroll. Vision models can read window screenshots. |
| [Chat and Code](docs/FEATURES.md#chat-and-code) | Keep everyday chats separate from coding projects. Attach files, branch a chat, **Steer** a live reply or **Queue** follow-ups while LocDex works. |
| [Projects and windows](docs/FEATURES.md#organise-your-work) | Group several folders into a project, pin and reorder work, and open a second conversation in its own window. |
| [Side tabs](docs/FEATURES.md#tabs-windows-and-summary) | Explore a side question without losing your draft. Browse files, write a Markdown note or launch Windows Terminal in the project folder. |
| [History migration](docs/FEATURES.md#bring-your-history) | Read local Codex and Claude Code sessions or import ChatGPT and Claude exports. Continue an entire conversation or drag across a numbered range. |
| [History sync](docs/FEATURES.md#keep-history-current) | Pick up later messages from connected Codex and Claude Code histories on a schedule. Refresh ChatGPT and Claude libraries with a newer export. |
| [Project memory](docs/FEATURES.md#memory-and-context) | Save decisions and preferences. Export a project as dated, numbered transcripts and recall relevant passages in a new chat. |
| [Long conversations](docs/FEATURES.md#memory-and-context) | Keep the full transcript while LocDex summarises older exchanges to fit your model’s context window. Check context and prompt-cache usage below the composer. |
| [Local models](docs/ARCHITECTURE.md#connecting-a-backend) | Find a Basalt or Strata installation and approve automatic startup. Switch models while keeping your conversation, draft, tabs and permissions. |
| [Coding tools](docs/FEATURES.md#coding-and-git) | Inspect files, run sandboxed PowerShell commands, review changes and undo or reapply supported edits. |
| [Specialists](docs/FEATURES.md#coding-and-git) | Give your selected model one of seven roles, from planning a change to reviewing a patch or running a test. Read the report in Summary. |
| [Git and GitHub](docs/FEATURES.md#coding-and-git) | Clone a repo, stage files, manage branches and worktrees, push changes and track issues. Draft commits and pull requests with local AI before publishing. |
| [Web research](docs/FEATURES.md#research-and-computer-use) | Search the web and images, read pages and check sources. Keep follow-up research in the background or watch it in tabs. |
| [Offline dictation](docs/ARCHITECTURE.md#the-voice-pipeline) | Press **Ctrl+Shift+D** to dictate an editable draft. On supported PCs, Whisper Base and RNNoise handle speech recognition and background noise locally. |
| [Voice conversations](docs/ARCHITECTURE.md#the-voice-pipeline) | Talk hands-free while the orb responds to your voice. Hear replies in one of eight British or American Kokoro voices and read the transcript when you finish. |
| [Summary and outputs](docs/FEATURES.md#tabs-windows-and-summary) | Follow progress, expand a reply’s work log, inspect sources, preview generated files and save a local summary. |
| [Permissions](docs/FEATURES.md#permissions) | Choose how project actions are approved, remember eligible decisions for the current chat and approve desktop control separately. |
| [Live monitor](docs/FEATURES.md#monitor-and-background-work) | Watch tokens per second, cache hits, context use, queued work, RAM, VRAM and available temperature readings. Toggle ESP on supported backends. |
| [Background tasks](docs/FEATURES.md#monitor-and-background-work) | Minimise to the tray while work continues. Get notified when a task needs approval, finishes or fails. Stop individual jobs from Tasks. |
| [Backup and recovery](docs/FEATURES.md#backup-and-recovery) | Back up chats, attachments, settings and memory. Verify and restore a backup into a separate workspace without overwriting your current one. |

## What runs where

| Component | Purpose | Included in setup |
| --- | --- | --- |
| LocDex | Native Windows interface, local history, project tools, memory and monitoring | Yes, with the .NET 10 desktop runtime |
| Whisper Base English Q5 and RNNoise | Transcribe microphone input and reduce background noise on supported PCs | Yes |
| Kokoro-82M | Read replies aloud with British and American voices | Yes |
| Basalt or Strata | Serve the language or vision model that answers your prompts | Install separately |
| Your chosen model | Write answers, interpret supported images and request tools | Configure in your backend |
| Windows code sandbox | Restrict project commands and edits | Optional setup download |

The **v0.25.2** app files take about **377 MiB** on disk. LocDex supports Windows 10 build 19041 or later on x64. Your inference engine and model need additional disk space and memory. You can update the engine independently. No separate AI monitor or workspace index service is required.

Setup checks the PC for optional voice and browser components. Open **Settings → Help → System status** to check again or get missing components from Microsoft. Whisper needs Windows 11, a [compatible CPU](docs/ARCHITECTURE.md#recognition-requirements) and the Visual C++ x64 runtime. Dictation can also use an installed Windows speech recogniser. Spoken replies use Kokoro and require Visual C++ x64. Web research needs Microsoft Edge WebView2.

## Get started

1. Download the [latest installer](https://github.com/mcaoestudios/LocDex/releases/latest/download/LocDex-Setup-x64.exe) and its [SHA-256 checksum](https://github.com/mcaoestudios/LocDex/releases/latest/download/LocDex-Setup-x64.exe.sha256). Verify the download before opening it.
2. Run setup. On **Backend folders**, check detected installations or use **Browse** to select the program folder. Grey paths are suggestions. Choose **Skip for now** if needed. Pick a memory folder, connect any existing histories and select the optional sandbox for Code tools. You can add histories later under **Settings → Imports & migration**.
3. Install [Basalt](https://github.com/jesdga95/basalt/releases/latest) or [Strata](https://github.com/Niko1221/Strata/releases/latest) if needed. Configure at least one model in that backend.
4. Open **Settings → Models**. Choose your backend and click **Start AI**. LocDex checks for a running service and looks for installed runtimes and server profiles. Review the paths before approving automatic launch. For a portable installation, choose **Installation & model folders**.
5. Choose a model from the server list. Start a chat or add a project folder. For voice, open **Settings → Voice** to preview the voices.

<details>
<summary>Verify the unsigned installer in PowerShell</summary>

Run this from the folder containing both downloads.

```powershell
$expected = (Get-Content -LiteralPath .\LocDex-Setup-x64.exe.sha256 -First 1).Split(' ')[0]
if ($expected -ne (Get-FileHash -LiteralPath .\LocDex-Setup-x64.exe -Algorithm SHA256).Hash) {
    throw 'Checksum mismatch'
}
'Checksum matches'
```

SHA-256 checks file integrity. It cannot authenticate the publisher if both files are replaced.

</details>

## Before you grant access

Local inference keeps the model request on your PC when you use a local backend. **Web searches, website visits, remote Git and GitHub actions, downloads and update checks use the network.** Commands, Git hooks and approved desktop actions can change files or send data. Review the [permission modes](docs/FEATURES.md#permissions) and [computer-use guide](docs/COMPUTER-USE.md) before enabling tools.

Workspace files and backups can contain private conversations, source material and attachments. Backups are unencrypted. When [reporting an issue](https://github.com/mcaoestudios/LocDex/issues), include the LocDex version, backend, Windows version and steps to reproduce. Remove personal paths, credentials, transcripts and screenshots of private work.

## For developers

Browse the [application source](src), [tests](tests), [build scripts](scripts) and [installer](installer). The [contributing guide](.github/CONTRIBUTING.md) explains where each feature lives and how to run the checks.

Read the [architecture, voice models and build instructions](docs/ARCHITECTURE.md) or review the [speech component notices](docs/VoiceNotices.txt). LocDex is an independent Windows project. It does not require a cloud AI account, train models or provide a hosted inference service.
