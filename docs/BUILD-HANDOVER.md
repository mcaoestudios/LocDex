# Next build handover

Prepared version: **0.25.10**. Source work is described in [Agent workflow integration](INTEGRATION.md). No compilation, tests, installer, installation or publication was performed in this pass, at the user's request. The installed app is unchanged.

## Prepared source

- Project-scoped index lookup with a bounded built-in fallback, source reads/search and scoped memory recall.
- Global, ancestor and nested project instructions, permission checks and exact text edits.
- Lead-owned specialist correction, independent review of mutations and lead acceptance, including command-side project changes.
- Conversation-owned command hosts with polling, input, stop and surviving-host reconnection after a GUI restart.
- Task continuation records, automatic context compaction, screenshot accounting and bounded failure diagnostics.
- Settings for optional knowledge connections and command controls, plus the existing backend update/version work integrated into this source tree.

## Build when requested

From the repository root:

```powershell
.\scripts\Build-Release.ps1 -SkipChecks -PublishDirectory bin\publish-0.25.10
```

This compiles and packages without running the optional application self-check. The publish folder must be new. Existing build output is left intact. Inno Setup and the required .NET SDK must be available. Compilation may expose issues that source inspection cannot establish.

The installer output is `installer/LocDex-Setup-x64.exe`, accompanied by its SHA-256 file. Do not publish a stale installer if compilation or packaging fails. Save work and stop active command hosts before replacing installed application files.

## User acceptance after building

Exercise index additions, moves and removals; memory exclusions; instruction precedence; scoped edits; command failures and restart reconnection; specialist correction and acceptance; long conversation compaction; screenshots; permission modes; web research; backend start/stop, model switching and ESP; hardware readings; and a fresh-PC installation.

## Known boundaries

Command input uses pipes. Full terminal/PTY support remains deferred. Dead processes cannot resume after a reboot. Source fingerprints use cached small-file hashes and metadata for large files and links. External changes outside the project are outside that comparison.

The separate shared supervisor and external index/memory helpers remain optional installations. Their machine-local configuration is not shipped as another user's configuration. The desktop has its own index fallback.

Public web research and desktop Computer Use are existing distinct tools. Browser automation now gates input actions on supported browser targets through the existing Computer Use executor, before approval and again before dispatch. Turning it off also applies during an already-approved request. Window listing and passive inspection remain under Computer Use permissions. The supported process list covers Chrome, Edge, Firefox, Brave, Opera, Vivaldi, Chromium, Arc, Zen, Waterfox, LibreWolf, Floorp, Thorium, DuckDuckGo, Internet Explorer, Mullvad Browser, Pale Moon and the generic browser process name. This is an application-level target check, not an OS restriction against arbitrary renamed programs, shell commands or embedded webviews. Authentication/native-request fault causes and complete browser interaction still need observed runtime evidence.

## Publication hygiene

Review the complete working diff before committing. Preserve unrelated work. Local Reddit evidence/scripts, conversation data, machine configuration, credentials and personal paths must not enter the public release. Changes under the separate shared-runtime directory are local integration work and are not automatically included by publishing this repository.
