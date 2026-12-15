# LocDex

LocDex is an independent Windows x64 desktop app for local AI chat and coding. It connects to a local Basalt or Strata server. It does not include an inference model or a cloud account.

## Install

Download `LocDex-Setup-x64.exe` and `LocDex-Setup-x64.exe.sha256` from [Releases](https://github.com/mcaoestudios/LocDex/releases). Run this in PowerShell in your download folder before launching setup.

```powershell
$expected = (Get-Content -LiteralPath .\LocDex-Setup-x64.exe.sha256 -First 1).Split(' ')[0]
if ($expected -ne (Get-FileHash -LiteralPath .\LocDex-Setup-x64.exe -Algorithm SHA256).Hash) { throw 'Checksum mismatch' }
```

The installer is unsigned. SHA-256 checks file integrity against the published hash. It cannot authenticate the publisher if both files are replaced. The installer includes the .NET desktop runtime, English speech recognition and local voices. Web research uses Edge WebView2. Code tools require a supported Windows sandbox configuration. Setup offers an optional sandbox download.

## Connect an engine

1. In **Settings → Models**, choose Basalt or Strata. Select the loopback port that matches your server. If a compatible service is already running, use **Refresh**.
2. LocDex checks local server health, standard installation folders, Windows uninstall entries and PATH. Use **Choose folder** for a portable installation. Detection never starts an unapproved executable.
3. If the engine is missing, use **Open GitHub** to visit the developer’s [Basalt releases](https://github.com/jesdga95/basalt/releases/latest) or [Strata releases](https://github.com/Niko1221/Strata/releases/latest). Install the engine, its dependencies and your chosen model following the developer’s instructions, then select **Scan again**. Neither backend, its Python environment nor its model weights are included in LocDex.
4. Choose a Basalt model pack or server configuration, a Strata Terminal server profile, or a standalone launcher that accepts no arguments. Strata Desktop must expose its model server for chat. Approve only trusted local installations. LocDex can automatically start future versions at the same executable path. If an update moves the executable, choose its new folder. If you change the server configuration, approve it again.
5. Use **Start AI** or **Stop AI** in the local monitor. **Force stop** can interrupt tasks and discard incomplete replies. Only processes launched and tracked by this LocDex session can be stopped. Servers launched elsewhere remain under their owner's control.

LocDex uses loopback HTTP. Keep the service private to your PC. It does not require a separate project index, telemetry app or agent runtime.

## Privacy and permissions

Workspace data stays in the current Windows profile or selected storage folder. Imported transcripts, backups and memories can contain sensitive information. Protect these files like your source projects. Review **Imports & migration** before connecting folders. Automatic sync skips projects that require approval. Temporary chats do not use shared transcript recall.

The selected local model processes prompts, enabled attachments and permitted memory. Semantic recall expands search terms locally. Summaries sample earlier exchanges and can omit details. Saved chat messages are preserved. Web research, downloads and optional GitHub update checks use the network. Shell commands, desktop actions and Git hooks can have effects outside LocDex. Review requests and work only with trusted projects. See [computer use](COMPUTER-USE.md).

## Build

Use Windows x64, the .NET 10 SDK and Inno Setup 6. The source includes the pinned speech assets and their [notices](VoiceNotices.txt). Use a clean checkout for release builds.

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o bin/public
dotnet bin/public/LocDex.dll --check
ISCC.exe LocDex.iss
```

The installer is written under `installer`. Use `Build-Release.ps1` to build and generate the checksum together. The release build contains no personal workspace, server profile, inference weights or chat history.
