[LocDex home](../README.md) · [Feature guide](FEATURES.md) · [Speech notices](VoiceNotices.txt)

# How LocDex works

LocDex is a C# and WPF desktop application targeting .NET 10 on Windows x64. It owns the interface, chat history, voice sessions, project permissions and tool execution. A separate local server owns model configuration and language inference. This separation lets you upgrade the server, change models or use an already running engine without reinstalling LocDex.

The prepared 0.25.10 source adds [agent workflow integration](INTEGRATION.md). It has not yet been compiled or validated. Measurements elsewhere in this document describe earlier builds and do not establish the resource use of these changes.

## From a prompt to a reply

```mermaid
flowchart TD
    A[Typed prompt or dictated text] --> B[LocDex Chat or Code]
    M[Permitted memory and recent messages] --> B
    B -->|Loopback HTTP| C[Basalt or Strata]
    C --> D[Your configured language or vision model]
    D -->|Streamed reply| E[Chat window]
    D -->|Tool request| F{LocDex permission checks}
    F -->|Approved action| G[Project tools, web research or Windows controls]
    G -->|Result| B
    E -->|Voice conversation| H[Kokoro speech output]
```

LocDex prepares the model context from the current message, supported attachments, preceding turns and permitted memory. It can summarise older messages when the conversation outgrows the active model's context window. The saved transcript and the model's current input are different things.

The reply streams back into the interface. A tool-capable model can request an action. LocDex checks the chat, project and permission scope before passing results back to the model. A supported backend can also supply reasoning text and token statistics. No extra local agent server or external project index is required.

## The voice pipeline

**Dictation** is for composing a message. Press **Ctrl+Shift+D**, speak, then finish and edit the text before sending. Press **Esc** to cancel and restore your draft. Dictation can run without a connected language model.

**Voice conversation** is for back-and-forth replies. Connect a model, clear the draft and attachments, then start a voice conversation. The orb responds to microphone level and shows listening, thinking, speaking and muted states. The transcript stays out of the way during the session. End the conversation to return to the messages. They follow the current chat's history settings.

| Stage | Component | What happens on the PC |
| --- | --- | --- |
| Capture | NAudio / Windows multimedia | Capture mono audio from the default microphone. Detect pauses to separate spoken turns. |
| Noise suppression | RNNoise | Process 10 ms blocks at 48 kHz when enabled, then resample for recognition. Off, Standard and Enhanced are available. Enhanced can soften quiet speech. |
| Recognition | Whisper Base English Q5 via Whisper.net and whisper.cpp | Decode 16 kHz audio to English text on the CPU. One decoder per session uses up to four threads. |
| Answer | Your selected Basalt or Strata model | Receive the transcribed question and chat context, then generate the reply. Project and computer tools are disabled for spoken turns. |
| Speech synthesis | Kokoro-82M v1.0 via ONNX Runtime | Convert reply text into speech using the selected voice, tokenizer and English pronunciation dictionaries. |
| Playback | NAudio | Play 24 kHz mono audio. LocDex can begin speaking a completed sentence while the rest of the answer streams in. |

LocDex closes microphone capture before sending a spoken turn and resumes listening after playback. You can mute the microphone and speaker independently, skip playback or end the conversation. This is turn-taking audio. It does not provide simultaneous two-way speech. Normal voice sessions do not save microphone recordings.

### Recognition requirements

Starting with v0.23.1, setup checks for Microsoft Visual C++ x64 runtime files used by Whisper, RNNoise and Kokoro. If needed, get the [Microsoft Visual C++ v14 x64 Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist) and reopen LocDex after installing it. Web research and browser tabs require the [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download). Missing components do not block text chat. **Settings → Help → System status** checks the current PC again.

The installer supports Windows x64 from Windows 10 build 19041. The bundled Whisper route specifically checks for **Windows 11 build 22000 or later** and **AVX2, FMA and F16C** CPU support. On PCs that miss this check, LocDex uses an installed Windows speech recogniser. That fallback needs a Windows recognition language. RNNoise settings apply to the Whisper route.

The recognition fallback affects microphone input only. **Kokoro supplies the spoken replies.** In **Settings → Voice**, press the play button to hear a local sample before selecting a voice.

| British English | American English |
| --- | --- |
| Emma, Alice, George, Daniel | Heart, Bella, Michael, Fenrir |

### What the speech models add

These are uncompressed file sizes from the v0.22.0 source tree. The installer compresses the files together.

| Asset | Approximate size | Role |
| --- | ---: | --- |
| `ggml-base.en-q5_1.bin` | 57.0 MiB | English speech recognition |
| `model_quantized.onnx` | 88.1 MiB | Shared Kokoro speech model |
| Eight voice style files | 4.0 MiB total | Individual voices using the shared model |

Pronunciation dictionaries, preview clips, native libraries and the .NET runtime take additional space. Your chat model is separate. See the [voice notices](VoiceNotices.txt) and [Kokoro source and hash list](../Assets/Kokoro/SHA256.txt).

## Connecting a backend

| Backend | Default port | Recognised installation layouts |
| --- | ---: | --- |
| Basalt | 8080 | `basalt.exe` at the installation root or in `bin` |
| Strata | 8095 | Strata Desktop executable, or a Terminal installation with `serve/server.py` and a supported local Python environment |

Ports are configurable. Keep the HTTP server bound to loopback. Strata Desktop needs to expose its model server. For Terminal, LocDex checks the installation root and `terminal/current` for the server and a Python executable in `python` or `.venv/Scripts`.

The installer checks common locations and supported version folders. Unchanged suggestions stay under automatic discovery. A manual selection is passed to the default workspace on first launch and checked again. Changing a previously approved executable requires confirmation and clears its old startup approval. Setup never launches a backend to test its path.

1. In **Settings → Models**, select the backend and port. LocDex probes local server health and checks standard install folders, Windows uninstall entries and PATH. Detection does not approve an executable.
2. If detection misses a portable copy, open **Installation & model folders**. Choose the installation folder or return to automatic detection. Configure up to four local folder shortcuts **per backend**.
3. **Start AI** checks the saved location first. Detection also recognises backend home and data directory variables, standard Windows installation locations, fixed-drive AI folders, current and numbered releases. When a Basalt installation includes `serve/server.py`, LocDex looks for the installation’s Python runtime and optional CUDA libraries. Changes to the library search path apply only to the child process.
4. LocDex checks for compatible JSON profiles at the installation root and in `run`, `config` and `profiles`. With one match it shows the startup details for approval. With several it asks which to review. If none are found, choose a server profile created by your backend. A busy port, missing dependency or early exit prompts a suggested fix. Unknown startup errors may require checking the backend log.
5. To manage startup, choose a compatible JSON server profile or a trusted standalone launcher that starts without arguments. The model-folder shortcuts open profile selection or Explorer. Strata Desktop manages its own library.
6. Approve only launchers and profiles you trust. Future executable versions at an approved path can run automatically. Moving to another launcher clears the previous approval. A changed JSON profile needs renewed approval.
7. Use **Start AI** or connect to the running service. **Connection check** reads health, model count, loaded model, context size and reported capabilities. Missing metadata means the capability may be unknown.

### Why a folder can contain models that never appear in the menu

LocDex asks the selected service for `/v1/models`. It does not recursively scan folders, import weights or start raw model packs. Configure the model in your backend first, then refresh. LocDex rechecks the server list before requesting a switch. A stale entry cannot be loaded through that switch request.

The client uses `/health` for readiness, `/v1/chat/completions` for streaming replies and backend-specific endpoints for status, load, unload, metrics and ESP. A server with only a chat endpoint may lack required features. Running more than one client against a backend means they can share model changes and ESP state.

### Startup, recovery and resource use

- **Stop AI** checks for idle work. For external servers, the red button verifies the loopback listener, Windows account, session, backend command and server health. It asks for confirmation, rechecks the listener, unloads the model, checks for new work and ends only the verified server process. **Force stop** is restricted to LocDex-launched process trees and can lose incomplete work.
- After a detected interruption, LocDex can retry the connection up to three times. It does not resubmit prompts or rerun tools. Optional **Restart after a crash** applies to an approved automatic launcher and has a five-minute cooldown.
- Whisper runs on the CPU. Kokoro runs sequentially with up to four CPU threads, with worker spinning disabled. The chosen language model normally accounts for much of the CPU, GPU and memory demand. Measure it separately from the desktop process.
- Open **Settings → Help → System status** to check hardware. LocDex combines Windows counters, available backend metrics, NVIDIA driver readings and compatible LibreHardwareMonitor or OpenHardwareMonitor providers. It does not install sensor drivers. A dash means a reading was unavailable.

### Idle memory and CPU

LocDex uses a native WPF window and connects to a separate inference process. You can read history and organise projects without loading a language model. The Windows x64 v0.23.0 download is about 175 MiB. Its unpacked application files total about 377 MiB, including the desktop runtime, offline speech models and voices. This excludes your backend, language models, workspace and optional sandbox.

We ran the [idle check](../tests/Check.cs) three times on one Windows 11 PC using the v0.23.0 release build. Each run opens a fresh window with an empty workspace, waits three seconds, measures process CPU time for ten seconds and records memory at the end.

| Run | Working set | Private bytes | Process CPU time over 10 seconds |
| --- | ---: | ---: | ---: |
| 1 | 134.4 MiB | 103.9 MiB | 172 ms |
| 2 | 133.0 MiB | 102.5 MiB | 94 ms |
| 3 | 132.9 MiB | 102.1 MiB | 141 ms |

The README quotes the median working set, the amount of physical memory resident for the process at that moment. Private bytes measure committed private memory and overlap with the working set. Do not add the two columns.

This test opens the desktop interface without the regular tray, sync or backend startup sequence. It excludes model inference, active speech and web browsing. Memory use varies with hardware, loaded conversations and active tools. To measure the same window on your PC, run this from the project root after a [self-contained build](#build-from-source).

```powershell
dotnet bin/public/LocDex.dll --measure
```

## Storage and access boundaries

| Data or action | Location or boundary |
| --- | --- |
| Original workspace | `%LOCALAPPDATA%\LocDex\workspace.json` holds saved chat and application state. Attachments and imported history use neighbouring directories. |
| Project memory | The configured memory folder contains a workspace-specific directory for learned preferences, approved project evidence and shared transcripts. |
| Restored workspace | A separate directory under `%LOCALAPPDATA%\LocDex\Workspaces`. Restart when ready to switch. |
| Code tools | Windows PowerShell with an optional standalone Codex sandbox runtime using Windows MXC. The installer offers a separate download. This does not require a GPT subscription. Full access runs with your Windows account's privileges. |
| Research | Microsoft Edge WebView2 with a private research profile. Requested queries, URLs and loaded resources can reach external services. |
| Desktop control | Windows accessibility APIs, targeted window messages, keyboard input and Windows Graphics Capture. See [scope and limitations](COMPUTER-USE.md). |
| Updates | The main window checks the latest public GitHub release once at startup, independently of the inference backend. Further checks require a manual request. Downloads require approval. LocDex checks the published size, SHA-256 digest, product and version before offering to open the download folder. You run setup when ready. |

## Source map

| Area | Start reading here |
| --- | --- |
| Window, navigation and settings | [Shell.xaml](../src/UI/Shell.xaml), [Shell.xaml.cs](../src/UI/Shell.xaml.cs), [Settings.cs](../src/Settings/Settings.cs) |
| Server discovery and process ownership | [EngineSetup.cs](../src/AI/EngineSetup.cs), [Engines.cs](../src/AI/Engines.cs), [EngineRecovery.cs](../src/AI/EngineRecovery.cs), [ModelLocations.cs](../src/AI/ModelLocations.cs) |
| Inference and context | [Basalt.cs](../src/AI/Basalt.cs) contains the shared backend client. [Inference.cs](../src/AI/Inference.cs) coordinates requests. [ContextMemory.cs](../src/Memory/ContextMemory.cs) manages input budgets. |
| Microphone and playback | [Voice.cs](../src/Voice/Voice.cs), [WhisperInput.cs](../src/Voice/WhisperInput.cs), [SpeechCleaner.cs](../src/Voice/SpeechCleaner.cs), [WindowsSpeech.cs](../src/Voice/WindowsSpeech.cs), [Kokoro.cs](../src/Voice/Kokoro.cs) |
| History and memory | [ArchiveStore.cs](../src/History/ArchiveStore.cs), [HistorySync.cs](../src/History/HistorySync.cs), [MigrationPolicy.cs](../src/Permissions/MigrationPolicy.cs), [SharedHistory.cs](../src/Memory/SharedHistory.cs), [WorkspaceBackup.cs](../src/Projects/WorkspaceBackup.cs) |
| Tools and permissions | [ProjectTools.cs](../src/Projects/ProjectTools.cs), [CommandRunner.cs](../src/Permissions/CommandRunner.cs), [Specialists.cs](../src/AI/Specialists.cs), [ComputerUse.cs](../src/ComputerUse/ComputerUse.cs), [ResearchView.cs](../src/Research/ResearchView.cs) |
| Git and GitHub | [GitPanel.cs](../src/Git/GitPanel.cs), [GitClient.cs](../src/Git/GitClient.cs), [GitHubClient.cs](../src/Git/GitHubClient.cs) |
| Monitoring and updates | [MonitorReader.cs](../src/Monitoring/MonitorReader.cs), [PcSetup.cs](../src/Settings/PcSetup.cs), [LocalUpdates.cs](../src/Updates/LocalUpdates.cs), [ReleaseFiles.cs](../src/Updates/ReleaseFiles.cs) |
| Dependencies and packaging | [LocDex.csproj](../LocDex.csproj), [LocDex.iss](../installer/LocDex.iss), [Build-Release.ps1](../scripts/Build-Release.ps1) |

## Build from source

Use a clean checkout on Windows x64 with the .NET 10 SDK and Inno Setup 6. The release script checks for stale publish output, builds the application, runs the self-check, compiles setup and generates the checksum. The installer uses the checked-in `Assets/SetupPanel.png`. To edit its text or artwork, change `scripts/Render-SetupPanel.ps1` and run it in an STA PowerShell session on Windows before packaging.

```powershell
.\scripts\Build-Release.ps1
```

The outputs are `installer\LocDex-Setup-x64.exe` and `installer\LocDex-Setup-x64.exe.sha256`. For an application-only build and self-check, run the following in a separate clean checkout.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o bin/public
dotnet bin/public/LocDex.dll --check
```

A successful self-check does not exercise a real model, microphone, graphics driver or every Windows configuration. When testing a change, use the relevant backend and hardware as well.
