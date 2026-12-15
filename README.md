<p align="center">
  <img src="Assets/LocDex.png" width="88" height="88" alt="LocDex logo">
</p>

# LocDex

**Bring your AI conversations, coding projects and voice assistant together on your Windows PC.** LocDex connects to a model you run through [Basalt](https://github.com/jesdga95/basalt) or [Strata](https://github.com/Niko1221/Strata). You can use it without a ChatGPT or Claude subscription.

[Download for Windows x64](https://github.com/mcaoestudios/LocDex/releases/latest) · [Screenshots](docs/SCREENSHOTS.md) · [Explore the features](docs/FEATURES.md) · [How it works](docs/ARCHITECTURE.md) · [Report an issue](https://github.com/mcaoestudios/LocDex/issues)

![LocDex Code with the Trail Atlas project, a coding conversation and a Summary panel showing progress, a reviewer and two output files](docs/screenshots/code.png)

*LocDex Code with Summary open. All screenshots use fictional projects, conversations and task results.*

## Why we built LocDex

Switching to a local model is easier than moving months of work. The conversation that explains *why* a project works a certain way may be in one app, the code in another folder and the next steps buried in an old reply. We built LocDex so you can bring those pieces back together and choose what the model gets to see.

**Imagine picking up a 1,350-message Codex project.** You remember that the design changed somewhere around message 250. Open the history, drag across message numbers 250–380 and choose **Continue in Code**. Confirm the working folder, then ask your local model to compare that decision with the current code. You can keep the entire transcript for reference and give the model just the part you need.

You can start from scratch too. Open **LocDex Chat** for everyday questions, dictate a draft, talk hands-free or allow a web lookup. Switch to **LocDex Code** when you want to work with files, commands, changes and Git. In [Settings → Git](docs/FEATURES.md#coding-and-git) you can clone a repository, review changes, draft a commit with your local model, push a branch and open a GitHub pull request.

## Switch between your libraries

Open the menu at the top left to switch between LocDex Code, LocDex Chat and your four history libraries. The arrows beside Codex and Claude Code refresh connected histories. Beside ChatGPT and Claude, they let you choose a newer export.

![Open sidebar selector showing LocDex Code, LocDex Chat, Codex history, Claude Code history, ChatGPT history and Claude history](docs/screenshots/libraries.png)

[See how to select messages, continue in Code, open tabs and talk to a local model →](docs/SCREENSHOTS.md)

## What you can do

| In LocDex | What it lets you do |
| --- | --- |
| [Chat and Code](docs/FEATURES.md#chat-and-code) | Keep separate libraries, organise projects, branch a conversation, attach files and images, and work in multiple windows. |
| [History migration](docs/FEATURES.md#bring-your-history) | Read local Codex and Claude Code histories, import ChatGPT and Claude exports, and continue all or part of a conversation. |
| [Project memory](docs/FEATURES.md#memory-and-context) | Save decisions and preferences, export ordered transcripts and recall relevant excerpts from a new chat. |
| [Coding tools](docs/FEATURES.md#coding-and-git) | Inspect files, make edits, run sandboxed commands, review changes and ask a specialist to check your work. |
| [Web and desktop](docs/FEATURES.md#research-and-computer-use) | Follow searches in browser tabs, inspect sources and give a capable local model permission to interact with Windows apps. |
| [Voice](docs/ARCHITECTURE.md#the-voice-pipeline) | Dictate editable text or have a spoken conversation with a responsive orb, noise suppression and eight local voices. |
| [Performance](docs/FEATURES.md#monitor-and-background-work) | See model speed, prompt cache, context, queue, RAM, VRAM and available hardware sensors beside the conversation. |
| [Recovery](docs/FEATURES.md#backup-and-recovery) | Reconnect after an interruption and restore a verified workspace backup separately from your current data. |

## What runs where

| Component | Purpose | Included in setup |
| --- | --- | --- |
| LocDex | Native Windows interface, local history, project tools, memory and monitoring | Yes, with the .NET 10 desktop runtime |
| Whisper Base English Q5 and RNNoise | Transcribe microphone input and reduce background noise on supported PCs | Yes |
| Kokoro-82M | Read replies aloud with British and American voices | Yes |
| Basalt or Strata | Serve the language or vision model that answers your prompts | Install separately |
| Your chosen model | Write answers, interpret supported images and request tools | Configure in your backend |
| Windows code sandbox | Restrict project commands and edits | Optional setup download |

The **v0.23.0** installer is about **175 MiB** and supports Windows 10 build 19041 or later on x64. Bundled Whisper recognition needs Windows 11 and a [compatible CPU](docs/ARCHITECTURE.md#recognition-requirements). Other PCs use an installed Windows speech recogniser. Spoken replies use Kokoro. Your inference engine and model need additional disk space and memory. You can update the engine independently of LocDex. Web research uses Microsoft Edge WebView2. No separate AI monitor or workspace index service is required.

## Get started

1. Download the [latest installer](https://github.com/mcaoestudios/LocDex/releases/latest/download/LocDex-Setup-x64.exe) and its [SHA-256 checksum](https://github.com/mcaoestudios/LocDex/releases/latest/download/LocDex-Setup-x64.exe.sha256). Verify the download before opening it.
2. Run setup. Choose your memory folder, connect any existing histories and select the optional sandbox if you plan to use Code tools. You can add histories later under **Settings → Imports & migration**.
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
